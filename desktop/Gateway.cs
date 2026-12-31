using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Data = System.Collections.Generic.Dictionary<string,object>;

namespace ForkGauge {
    partial class Desk {
        enum Provider { ChatGPT, BuiltIn, Magpie, Codex, Compatible, Local }
        static bool Bundled(Provider source) { return source == Provider.BuiltIn || source == Provider.ChatGPT; }
        static bool ViaMagpie(Provider source) { return Bundled(source) || source == Provider.Magpie; }
        const string ChatPrefix = "chatgpt-api/";
        static bool ChatModel(string name) {
            return ValidModel(name) && name.StartsWith(ChatPrefix, StringComparison.Ordinal) &&
                name.LastIndexOf('/') == ChatPrefix.Length - 1 && name.Length > ChatPrefix.Length;
        }
        static string ModelLabel(string name) {
            return ChatModel(name) ? name.Substring(ChatPrefix.Length) : name;
        }
        sealed class ConnectionIssue : Exception {
            public ConnectionIssue(string message) : base(message) {}
        }
        sealed class ModelAnswer {
            public string Text, Model;
            public long? Input, Cached, Output, Tokens, Reasoning;
            public long? FreshInput { get { return Tokens.HasValue ? Input - Cached : null; } }
        }
        static readonly Regex ModelName = new Regex(@"^[\p{L}\p{N}_][\p{L}\p{N}._/+:@ -]{0,199}\z");
        static bool ValidModel(string value) {
            return !String.IsNullOrWhiteSpace(value) && ModelName.IsMatch(value) && !Secret.IsMatch(value);
        }
        static Uri GatewayRoot(Provider source, string address) {
            Uri root;
            string raw = address.Trim().TrimEnd('/');
            if (source == Provider.Magpie) {
                int port;
                if (!Int32.TryParse(raw, out port) || port < 1 || port > 65535)
                    throw new ConnectionIssue("请填写 Magpie 的本机端口，默认 3425。");
                return new Uri("http://127.0.0.1:" + port + "/v1/");
            }
            if (source != Provider.Compatible || !Uri.TryCreate(raw + "/", UriKind.Absolute, out root) ||
                raw.IndexOfAny("?#\\@%\r\n\t ".ToCharArray()) >= 0 ||
                root.UserInfo.Length != 0 || root.Query.Length != 0 || root.Fragment.Length != 0 ||
                !Regex.IsMatch(root.AbsolutePath, @"^/[a-zA-Z0-9_./-]*$") || Secret.IsMatch(raw) ||
                (root.Scheme != "https" && !(root.Scheme == "http" &&
                    (root.Host == "127.0.0.1" || root.Host == "[::1]" || root.Host == "localhost"))))
                throw new ConnectionIssue("请用 HTTPS 服务地址，密钥单独填写。本机可用 http://127.0.0.1:11434/v1。");
            return root;
        }
        static HttpMessageHandler GatewayHandler() {
#if PREVIEW
            return new FixtureGateway();
#else
            return new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false,
                UseProxy = false, UseDefaultCredentials = false };
#endif
        }
        static async Task<Data> GatewayJson(Uri uri, string key, object request, string sessionId, CancellationToken cancel, Action dispatch = null) {
            if (LocalOnly && !PermittedLocalRequest(uri, key, request != null, sessionId))
                throw new ConnectionIssue("仅本机模式只允许指定的本机模型接口。");
            using (var client = new HttpClient(GatewayHandler()))
            using (var message = new HttpRequestMessage(request == null ? HttpMethod.Get : HttpMethod.Post, uri)) {
                client.Timeout = TimeSpan.FromSeconds(request == null ? 10 : 180);
                client.MaxResponseContentBufferSize = 4 * 1024 * 1024;
                message.Headers.UserAgent.ParseAdd("ForkGauge/0.2.0");
                if (!String.IsNullOrEmpty(key)) {
                    if (!Regex.IsMatch(key, @"^[!-~]{1,4096}\z"))
                        throw new ConnectionIssue("密钥格式无效，请检查是否包含空格或换行。");
                    message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                }
                if (sessionId != null) message.Headers.Add("X-Magpie-Session", sessionId);
                var json = new JavaScriptSerializer { MaxJsonLength = 4194304 };
                if (request != null) message.Content = new StringContent(json.Serialize(request), Encoding.UTF8, "application/json");
                cancel.ThrowIfCancellationRequested();
                if (dispatch != null) dispatch();
                using (var response = await client.SendAsync(message, cancel).ConfigureAwait(false)) {
                    int code = (int)response.StatusCode;
                    if (code >= 300 && code < 400) throw new ConnectionIssue("服务要求跳转。已阻止转发，请核对最终地址。");
                    if (code == 401 || code == 403) throw new ConnectionIssue("服务拒绝访问。请检查密钥、模型权限或登录状态。");
                    var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode) {
                        if (body.Contains("gateway_key_limit_off")) throw new ConnectionIssue("网关限额服务不可用，本次已停止。");
                        if (body.Contains("gateway_key_limit")) throw new ConnectionIssue("已触发网关密钥限额。请等待额度重置。");
                        if (code == 429) throw new ConnectionIssue("服务限流或额度不足，未自动重试。");
                        throw new ConnectionIssue("服务返回 HTTP " + code + "。请检查服务地址和模型名。");
                    }
                    var data = json.Deserialize<Data>(body);
                    if (data == null || data.ContainsKey("error")) throw new ConnectionIssue("服务未返回有效结果。");
                    return data;
                }
            }
        }
        static async Task VerifyMagpie(Uri root, CancellationToken cancel, string internalKey = null) {
            var hello = await GatewayJson(new Uri(root, "/api/hello"), internalKey, null, null, cancel);
            if (Str(hello, "name") != "magpie") throw new ConnectionIssue("无法核对本机网关身份，已停止。");
        }
        static async Task<string[]> ModelCatalog(Provider source, Uri root, string key, CancellationToken cancel, bool allowEmpty = false) {
            if (ViaMagpie(source)) await VerifyMagpie(root, cancel, Bundled(source) ? key : null);
            var catalog = await GatewayJson(new Uri(root, "models"), key, null, null, cancel);
            var names = Rows(catalog, "data").Where(row => Str(row, "kind") == "" || Str(row, "kind") == "chat")
                .Select(row => row["id"] as string).Where(ValidModel).Distinct(StringComparer.Ordinal)
                .Where(name => source != Provider.ChatGPT || ChatModel(name))
                .OrderByDescending(name => name.StartsWith("group/", StringComparison.Ordinal))
                .ThenBy(name => name, StringComparer.OrdinalIgnoreCase).Take(2048).ToArray();
            if (names.Length == 0 && !allowEmpty) throw new ConnectionIssue(source == Provider.ChatGPT ?
                "未发现 ChatGPT 模型。请先登录，或检查账号权限。任务已保留。" : source == Provider.BuiltIn ?
                "内置网关已启动。点“账号与模型”添加服务，完成后回到这里读取模型。任务已保留。" :
                "没有可用的对话模型。请先在服务中启用模型或检查密钥权限。");
            return names;
        }
        static long? TokenValue(Data usage, string field) {
            object value;
            if (usage == null || !usage.TryGetValue(field, out value) || !(value is int || value is long)) return null;
            long amount = Convert.ToInt64(value);
            return amount >= 0 && amount <= 9007199254740991L ? amount : (long?)null;
        }
        static ModelAnswer Meter(string content, string model, Data usage, bool native) {
            if (String.IsNullOrWhiteSpace(content) || content.Length > 100000)
                throw new ConnectionIssue("回复为空或过长，未标记为成功。请缩小任务后核查。");
            var input = TokenValue(usage, native ? "input_tokens" : "prompt_tokens");
            var output = TokenValue(usage, native ? "output_tokens" : "completion_tokens");
            var cached = native ? TokenValue(usage, "cached_input_tokens") : TokenValue(Map(usage, "prompt_tokens_details"), "cached_tokens");
            var reasoning = native ? TokenValue(usage, "reasoning_output_tokens") :
                TokenValue(Map(usage, "completion_tokens_details"), "reasoning_tokens");
            if (Flag(usage, "magpie_cache_unknown")) cached = null;
            long? total = TokenValue(usage, "total_tokens");
            bool hasTotal = usage != null && usage.ContainsKey("total_tokens") && usage["total_tokens"] != null;
            if (!hasTotal) total = input + output;
            if (Map(usage, "magpie_estimated") != null || Map(usage, "magpie_deferred") != null ||
                cached > input || cached > total || input > total || output > total ||
                (input.HasValue && output.HasValue && total != input + output)) total = null;
            return new ModelAnswer { Text = Mask(content.Trim()), Model = ValidModel(model) ? model : "",
                Tokens = total, Input = input, Cached = cached > input ? null : cached, Output = output,
                Reasoning = output.HasValue && reasoning <= output ? reasoning : null };
        }
        static async Task<ModelAnswer> CompleteText(Provider source, Uri root, string key, string model, string text, CancellationToken cancel, Action dispatch = null) {
            if (LocalOnly && source != Provider.Local) throw new ConnectionIssue("仅本机模式不调用外部模型。");
            if (!ValidModel(model)) throw new ConnectionIssue("请先选择对话模型。");
            if (source == Provider.Local) {
                if (!String.IsNullOrEmpty(key) || root != LocalRoot(root.Port))
                    throw new ConnectionIssue("本机接口已改变，请重新匹配。");
                var current = await InspectLocal(root.Port, cancel);
                if (!current.Models.Contains(model))
                    throw new ConnectionIssue("本机模型已变更或停止。未发送任务，请重新匹配。");
                cancel.ThrowIfCancellationRequested();
            }
            bool magpie = ViaMagpie(source);
            if (source == Provider.ChatGPT && !ChatModel(model)) throw new ConnectionIssue("请选择 ChatGPT 模型。");
            if (magpie) {
                var current = await ModelCatalog(source, root, key, cancel, true);
                if (!current.Contains(model)) throw new ConnectionIssue("预览中的模型已不在网关目录中。任务未发送，请重新匹配。");
                cancel.ThrowIfCancellationRequested();
            }
            var request = new { model, stream = false, messages = new[] { new { role = "user", content = text } } };
            var result = await GatewayJson(new Uri(root, "chat/completions"), key, request,
                magpie ? Guid.NewGuid().ToString("N") : null, cancel, dispatch);
            var choice = Rows(result, "choices").FirstOrDefault();
            if (Str(choice, "finish_reason") != "stop")
                throw new ConnectionIssue("服务没有确认完整结束，截断或工具调用不计为已交付。");
            var answer = Map(choice, "message");
            if (answer == null || answer.ContainsKey("tool_calls") && answer["tool_calls"] != null ||
                !answer.ContainsKey("content") || !(answer["content"] is string))
                throw new ConnectionIssue("需要完整的文本回复。未运行任何模型工具调用。");
            return Meter((string)answer["content"], Str(result, "model"), Map(result, "usage"), false);
        }
        static async Task<ModelAnswer> RunNative(string exe, string prompt, CancellationToken cancel, Action dispatch = null) {
            if (LocalOnly) throw new ConnectionIssue("仅本机模式不调用 Codex。");
            using (var child = new Process { StartInfo = WorkerConfig(exe) })
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel)) {
                timeout.CancelAfter(TimeSpan.FromMinutes(3));
                timeout.Token.ThrowIfCancellationRequested();
                child.Start();
                using (timeout.Token.Register(() => {
                    try { if (!child.HasExited) child.Kill(); }
                    catch (InvalidOperationException) {}
                    catch (System.ComponentModel.Win32Exception) {}
                })) {
                    var output = child.StandardOutput.ReadToEndAsync();
                    child.ErrorDataReceived += (sender, args) => {};
                    child.BeginErrorReadLine();
                    try {
                        var bytes = Encoding.UTF8.GetBytes(prompt);
                        timeout.Token.ThrowIfCancellationRequested();
                        if (dispatch != null) dispatch();
                        await child.StandardInput.BaseStream.WriteAsync(bytes, 0, bytes.Length, timeout.Token);
                        child.StandardInput.Close();
                        await Task.Run(() => child.WaitForExit());
                        timeout.Token.ThrowIfCancellationRequested();
                        if (child.ExitCode != 0) throw new ConnectionIssue("Codex 未完成。请确认官方 CLI 版本和默认登录。");
                        return ParseNative(await output);
                    } finally {
                        timeout.Cancel();
                    }
                }
            }
        }
    }
}
