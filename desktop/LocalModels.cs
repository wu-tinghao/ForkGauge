using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Data = System.Collections.Generic.Dictionary<string,object>;

namespace ForkGauge {
    partial class Desk {
        // One Desk per process. The transport also enforces the active scope.
        static bool LocalOnly = true;
        static bool allowLlama;
        const int Ollama = 11434, Studio = 1234, Llama = 8080;
        static bool AllowedPort(int port) {
            return port == Ollama || port == Studio || (allowLlama && port == Llama);
        }
        static string LocalServices { get { return allowLlama ? "Ollama、LM Studio 或 llama.cpp" : "Ollama 或 LM Studio"; } }
        static bool PermittedLocalRequest(Uri uri, string key, bool post, string session) {
            if (uri == null || !uri.IsAbsoluteUri || uri.Scheme != "http" || uri.Host != "127.0.0.1" ||
                !AllowedPort(uri.Port) || uri.UserInfo != "" || uri.Query != "" || uri.Fragment != "" ||
                !String.IsNullOrEmpty(key) || session != null) return false;
            if (post) return uri.AbsolutePath == "/v1/chat/completions";
            return uri.AbsolutePath == "/v1/models" || (uri.Port == Ollama ?
                uri.AbsolutePath == "/api/tags" || uri.AbsolutePath == "/api/ps" :
                uri.Port == Llama ? uri.AbsolutePath == "/props" : uri.AbsolutePath == "/api/v1/models");
        }
        sealed class LocalCatalog {
            public int Port;
            public string[] Models = new string[0];
            public readonly HashSet<string> Warm = new HashSet<string>(StringComparer.Ordinal);
            public readonly Dictionary<string,long> Sizes = new Dictionary<string,long>(StringComparer.Ordinal);
            public bool Loaded { get { return Models.Any(Warm.Contains); } }
        }
        int localPort;
        bool matching;
        string lastSource = "";
        static Uri LocalRoot(int port) {
            if (!AllowedPort(port)) throw new ConnectionIssue("请先匹配本机模型。");
            return new Uri("http://127.0.0.1:" + port + "/v1/");
        }
        static string LocalName(int port) { return port == Ollama ? "Ollama" : port == Studio ? "LM Studio" :
            port == Llama ? "llama.cpp" : "本机模型"; }
        static bool LocalTextName(string name) {
            return ValidModel(name) && !Regex.IsMatch(name, @"cloud|remote|embed|rerank|(^|[/_.:-])(clip|whisper|tts|ocr)([/_.:-]|$)", RegexOptions.IgnoreCase);
        }
        static bool HasLocalWeights(Data row, bool ollama) {
            string format = Str(ollama ? Map(row, "details") : row, "format");
            return (format == "gguf" || (!ollama && format == "mlx")) &&
                TokenValue(row, ollama ? "size" : "size_bytes") > 1048576 &&
                Str(row,"remote_model") == "" && Str(row,"remote_host") == "" && !Flag(row,"cloud");
        }
        // A running model is a ranking hint only. Its name and digest must
        // agree with /api/tags. Older servers can omit the optional endpoint.
        static async Task<string[]> RunningOllama(Uri root, Dictionary<string,string> digests, CancellationToken cancel) {
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel)) {
                limit.CancelAfter(650);
                try {
                    var body = await GatewayJson(new Uri(root, "/api/ps"), null, null, null, limit.Token);
                    return Rows(body,"models").Take(2048).Where(row => {
                        string digest;
                        return digests.TryGetValue(Str(row,"name"),out digest) && digest != "" &&
                            digest == Str(row,"digest") && Str(row,"remote_host") == "" &&
                            Str(row,"remote_model") == "" && !Flag(row,"cloud");
                    }).Select(row => Str(row,"name")).ToArray();
                } catch (Exception) { cancel.ThrowIfCancellationRequested(); return new string[0]; }
            }
        }
        static LocalCatalog PickLocal(IEnumerable<LocalCatalog> catalogs, int preferredPort) {
            return catalogs.Where(c => c.Models.Length > 0).OrderByDescending(c => c.Loaded)
                .ThenByDescending(c => c.Port == preferredPort).FirstOrDefault();
        }
        static Task<LocalCatalog[]> InspectAllowed(CancellationToken cancel) {
            var ports = allowLlama ? new[] { Ollama,Studio,Llama } : new[] { Ollama,Studio };
            return Task.WhenAll(ports.Select(p => InspectLocal(p,cancel)));
        }
        // Narrow single-model llama-server support. No generic OpenAI proxy,
        // filesystem access, discovery of model paths or management requests.
        static async Task<LocalCatalog> InspectLlama(Uri root, CancellationToken cancel) {
            var result = new LocalCatalog { Port = Llama };
            var props = await GatewayJson(new Uri(root,"/props"),null,null,null,cancel);
            string alias = Str(props,"model_alias");
            if (!LocalTextName(alias) || !Str(props,"model_path").EndsWith(".gguf",StringComparison.OrdinalIgnoreCase) ||
                Str(props,"model_path").Contains("://") || Str(props,"model_path").StartsWith(@"\\") ||
                Str(props,"build_info") == "" || Str(props,"chat_template") == "" ||
                Map(props,"default_generation_settings") == null || !(TokenValue(props,"total_slots") > 0) ||
                Flag(props,"embedding") || Flag(props,"embeddings") || Flag(props,"reranking") ||
                Flag(props,"cors_proxy_enabled") || Flag(props,"is_sleeping")) return result;
            var catalog = await GatewayJson(new Uri(root,"models"),null,null,null,cancel);
            var rows = Rows(catalog,"data").Take(2).ToArray();
            if (rows.Length != 1) return result;
            var model = rows[0];
            var meta = Map(model,"meta");
            var bytes = TokenValue(meta,"size");
            if (Str(model,"id") != alias || Str(model,"object") != "model" || Str(model,"owned_by") != "llamacpp" ||
                !(bytes > 1048576) || !(TokenValue(meta,"n_params") > 0) || !(TokenValue(meta,"n_ctx") > 0) ||
                Str(model,"remote_host") != "" || Str(model,"remote_model") != "" || Flag(model,"cloud") ||
                (Str(model,"kind") != "" && Str(model,"kind") != "chat")) return result;
            result.Models = new[] { alias };
            result.Sizes[alias] = bytes.Value;
            result.Warm.Add(alias);
            return result;
        }
        // Fixed loopback runtimes only. Native inventory must agree with
        // the chat endpoint. A generic /v1/models list can include cloud aliases.
        static async Task<LocalCatalog> InspectLocal(int port, CancellationToken cancel) {
            var root = LocalRoot(port);
            var result = new LocalCatalog { Port = port };
            bool ollama = port == Ollama;
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel)) {
                limit.CancelAfter(TimeSpan.FromMilliseconds(2500));
                try {
                    if (port == Llama) return await InspectLlama(root,limit.Token);
                    var inventory = await GatewayJson(new Uri(root, ollama ? "/api/tags" : "/api/v1/models"),
                        null, null, null, limit.Token);
                    var known = result.Sizes;
                    var digests = new Dictionary<string,string>(StringComparer.Ordinal);
                    foreach (var model in Rows(inventory,"models").Take(2048)) {
                        if (!HasLocalWeights(model, ollama)) continue;
                        var name = Str(model, ollama ? "name" : "key");
                        if (!LocalTextName(name) || (!ollama && Str(model,"type") != "llm")) continue;
                        var size = TokenValue(model, ollama ? "size" : "size_bytes").Value;
                        known[name] = size;
                        if (ollama) digests[name] = Str(model, "digest");
                        if (!ollama && model.ContainsKey("loaded_instances") && model["loaded_instances"] != null)
                            foreach (var instance in Rows(model, "loaded_instances")) {
                                var id = Str(instance,"id");
                                if (!LocalTextName(id)) continue;
                                known[id] = size;
                                result.Warm.Add(id);
                                result.Warm.Add(name);
                            }
                    }
                    if (known.Count == 0) return result;
                    var listing = ModelCatalog(Provider.Local, root, null, limit.Token, true);
                    if (ollama && digests.Values.Any(d => d != "")) {
                        var both = await Task.WhenAll(listing,RunningOllama(root,digests,limit.Token));
                        result.Warm.UnionWith(both[1]);
                    }
                    var chat = await listing;
                    result.Models = chat.Where(known.ContainsKey).OrderByDescending(result.Warm.Contains)
                        .ThenBy(name => known[name]).ThenBy(name => name, StringComparer.Ordinal).ToArray();
                } catch (Exception) {
                    cancel.ThrowIfCancellationRequested();
                    // No retries, prompts, credential fallback or remote discovery.
                }
            }
            return result;
        }
        async Task MatchLocal(bool preview, bool repeat) {
            if (directJob != null) return;
            ForgetAnswer();
            int pinned = repeat ? localPort : 0;
            string preferred = provider == Provider.Local ? mainModel : "";
            if (Bundled(provider)) embedded.Dispose();
            provider = Provider.Local;
            settings = moreSources = explainLogin = false;
            secretBox.Clear();
            ForgetConnection();
            localPort = 0;
            matching = true;
            directJob = new CancellationTokenSource();
            try {
                Draw();
                var cancel = directJob.Token;
                var catalogs = pinned == 0
                    ? await InspectAllowed(cancel)
                    : new[] { await InspectLocal(pinned, cancel) };
                cancel.ThrowIfCancellationRequested();
                var best = PickLocal(catalogs, pinned != 0 ? pinned : lastSource == "ollama" ? Ollama :
                    lastSource == "studio" ? Studio : 0);
                if (best == null) {
                    if (!LocalOnly && workerPath == null) workerPath = LocateCodex();
                    throw new ConnectionIssue("未匹配到可用的本机对话模型。请先启动 " +
                        (pinned == 0 ? LocalServices : LocalName(pinned)) +
                        " 的本地服务并加载模型。未切换到云端。");
                }
                localPort = best.Port;
                catalog = best.Models;
                mainModel = catalog.Contains(preferred) ? preferred : catalog[0];
                if (best.Port != Llama) RememberSource(best.Port == Ollama ? "ollama" : "studio");
                connectionNote = "已匹配 " + LocalName(localPort) + "，可选择 " + N(catalog.Length) + " 个模型。";
            } catch (Exception error) {
                localPort = pinned;
                connectionError = true;
                connectionNote = directJob.IsCancellationRequested ? "已停止匹配，任务已保留。" : Problem(error, false);
            } finally {
                directJob.Dispose();
                directJob = null;
                matching = false;
                if (!closed && preview && !connectionError && !String.IsNullOrWhiteSpace(directText) &&
                    directText.Length <= PromptLimit) PreviewCalls("new");
                else if (!closed) RefreshDirect();
            }
        }
        FrameworkElement LocalControls() {
            var form = Stack();
            if (catalog.Length > 0) {
                form.Children.Add(Pad(Ends(Selector("使用模型", catalog, mainModel, name => mainModel = name),
                    Pad(Secondary(settings ? "收起设置" : "连接设置", () => { settings = !settings; Draw(); }), 8)), 0, 9));
            }
            if (connectionNote != "") form.Children.Add(Pad(Type(connectionNote, 13, connectionError ? Warn : Sub), 0, 6));
            if (!LocalOnly && connectionError && !String.IsNullOrEmpty(workerPath)) {
                form.Children.Add(Pad(Ends(Type("需要联网时，也可以使用本机 Codex 的默认账号。", 12, Sub),
                    Secondary("沿用 Codex 登录", ReuseCodex)), 0, 8));
            }
            return form;
        }

        // Persist only a fixed source label. Never read other applications'
        // login stores or remember keys, paths, URLs, prompts or account IDs.
        static string SourceFile(bool create) {
            var local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (String.IsNullOrWhiteSpace(local) || !Path.IsPathRooted(local) || local.StartsWith(@"\\")) return null;
            var dir = Path.Combine(local,"ForkGauge");
            if (!Directory.Exists(dir)) {
                if (!create) return null;
                Directory.CreateDirectory(dir);
            }
            var path = Path.Combine(dir, LocalOnly ? "last-local.txt" : "last-source.txt");
            if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0 ||
                File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return null;
            return path;
        }
        void RestoreSource() {
#if !PREVIEW
            lastSource = "";
            try {
                var path = SourceFile(false);
                if (path != null && File.Exists(path) && new FileInfo(path).Length <= 16) lastSource = File.ReadAllText(path);
            } catch (Exception) { lastSource = ""; }
#endif
            if (LocalOnly) {
                provider = Provider.Local;
                if (lastSource != "ollama" && lastSource != "studio" && lastSource != "off") lastSource = "";
            }
            if (lastSource == "ollama" || lastSource == "studio") {
                localPort = lastSource == "ollama" ? Ollama : Studio;
                provider = Provider.Local;
            } else if (lastSource == "codex") provider = Provider.Codex;
            else if (lastSource == "gateway") provider = Provider.BuiltIn;
            else if (lastSource == "external") provider = Provider.Magpie;
            else if (lastSource != "chatgpt" && lastSource != "off") lastSource = "";
        }
        void RememberSource(string source, bool explicitChoice = false) {
            if (source == "off") { acceptedPicks.Clear(); ForgetAnswer(); }
            if (lastSource == "off" && !explicitChoice) return;
#if !PREVIEW
            try {
                var path = SourceFile(true);
                if (path == null) throw new IOException();
                File.WriteAllText(path, source);
            } catch (Exception) {
                if (explicitChoice) Fail("未能保存设置。请检查本机应用数据目录的写入权限。");
                return;
            }
#endif
            lastSource = source;
        }
    }
}
