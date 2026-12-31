using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Data = System.Collections.Generic.Dictionary<string,object>;

namespace ForkGauge {
    partial class Desk {
        EmbeddedGateway embedded = new EmbeddedGateway();

        // Only this window's process belongs to this job. Never attach to an
        // existing gateway, service, tray application or another user's profile.
        sealed class EmbeddedGateway : IDisposable {
            const string Digest = "DF23042C7E6A0205CA5B6DC3CF5DC1792C01D77D6A904ED7A46FEC1CB2B4576A";
            Process child;
            FileStream lease;
            IntPtr job;
            IPAddress managementHost;
            string endpoint, admin, adminKey, directory;
            public string Key { get; private set; }
            public bool Active { get { return child != null && !child.HasExited; } }
            public Uri Root {
                get {
#if PREVIEW
                    return new Uri("http://127.0.0.1:3425/v1/");
#else
                    if (!OwnsEndpoint()) throw new ConnectionIssue("内置网关已断开。请返回首页重新连接。");
                    return new Uri("http://" + endpoint + "/v1/");
#endif
                }
            }

            [DllImport("kernel32.dll")] static extern IntPtr CreateJobObject(IntPtr attributes, string name);
            [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int kind, IntPtr buffer, uint size);
            [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
            [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
            void Attach() {
                job = CreateJobObject(IntPtr.Zero, null);
                // JOBOBJECT_EXTENDED_LIMIT_INFORMATION, BasicLimitInformation.LimitFlags.
                byte[] limits = new byte[IntPtr.Size == 8 ? 144 : 112];
                BitConverter.GetBytes(0x2000).CopyTo(limits, 16); // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                var pin = GCHandle.Alloc(limits, GCHandleType.Pinned);
                try {
                    if (job == IntPtr.Zero || !SetInformationJobObject(job, 9, pin.AddrOfPinnedObject(), (uint)limits.Length)
                        || !AssignProcessToJobObject(job, child.Handle)) {
                        if (!child.HasExited) child.Kill();
                        throw new ConnectionIssue("无法限制内置网关的进程生命周期，已停止启动。");
                    }
                } finally { pin.Free(); }
            }
            public void Dispose() {
                if (job != IntPtr.Zero) { CloseHandle(job); job = IntPtr.Zero; }
                if (child != null) {
                    try { child.WaitForExit(1500); } catch (InvalidOperationException) {}
                    child.Dispose();
                    child = null;
                }
                if (lease != null) { lease.Dispose(); lease = null; }
                Key = adminKey = endpoint = admin = null;
            }
            static string RandomCode() {
                var bytes = new byte[24];
                using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
                return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
            }
            static string PickAddress(IPAddress host) {
                var socket = new TcpListener(host, 0);
                try { socket.Start(); return socket.LocalEndpoint.ToString(); }
                finally { socket.Stop(); }
            }
            static void RejectLink(string path) {
                if ((File.Exists(path) || Directory.Exists(path)) &&
                    (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new ConnectionIssue("内置网关目录包含链接。请检查安装位置和本机数据目录。");
            }
            static string Subdir(string root, string name) {
                string path = Path.Combine(root, name);
                RejectLink(path);
                Directory.CreateDirectory(path);
                return path;
            }
            static void CreateInitial(string path, string content) {
                RejectLink(path);
                if (File.Exists(path)) return;
                using (var file = File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                    byte[] bytes = Encoding.UTF8.GetBytes(content);
                    file.Write(bytes, 0, bytes.Length);
                }
            }
            static string Binary() {
                string bin = Folder == AppFolder ? Path.Combine(Folder, "gateway") :
                    Path.Combine(Folder, "private", "magpie-0.1.7651");
                string exe = Path.Combine(bin, "magpie.exe");
                RejectLink(bin);
                RejectLink(exe);
                if (!File.Exists(exe) || Directory.Exists(Path.Combine(bin, "data")) || File.Exists(Path.Combine(bin, ".portable")))
                    throw new ConnectionIssue("缺少独立网关或检测到其他配置。请完整解压新版，或选择其他接入方式。");
                using (var hash = SHA256.Create())
                using (var file = File.OpenRead(exe))
                    if (BitConverter.ToString(hash.ComputeHash(file)).Replace("-", "") != Digest)
                        throw new ConnectionIssue("内置网关文件与发布版本不符，已阻止启动。请重新解压。");
                return exe;
            }
            ProcessStartInfo Prepare(string exe, bool chat) {
                var local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
                if (String.IsNullOrEmpty(local) || !Path.IsPathRooted(local) || local.StartsWith(@"\\"))
                    throw new ConnectionIssue("找不到本机应用数据目录。");
                string home = Subdir(Subdir(local, "ForkGauge"), chat ? "ChatGPT-1" : "Gateway-1");
                string lockFile = Path.Combine(home, "window.lock");
                RejectLink(lockFile);
                try { lease = File.Open(lockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException) { throw new ConnectionIssue("内置网关正被其他窗口使用。请在原窗口继续或切换接入方式。"); }
                string config = Subdir(home, "config");
                directory = Subdir(config, "magpie");
                var settings = Path.Combine(directory, "settings.json");
                var json = new JavaScriptSerializer();
                CreateInitial(settings, json.Serialize(new {
                    localKey = true, noAccountDiscovery = !chat, noMemory = true, noStats = true, noAutoUpdate = true,
                    hideRequestText = true, requestArchive = false, gatewayMode = "on", name = "ForkGauge"
                }));
                var flags = json.Deserialize<Data>(File.ReadAllText(settings));
                if (!Flag(flags, "localKey") || Flag(flags, "lan") || Flag(flags, "tunnels"))
                    throw new ConnectionIssue("请保持内置网关的本机密钥验证开启，并关闭网络共享。");
                string clientKey = Path.Combine(directory, "local-key");
                CreateInitial(clientKey, "local-" + RandomCode());
                Key = File.ReadAllText(clientKey).Trim();
                if (!Regex.IsMatch(Key, @"^local-[0-9a-f]{48}\z"))
                    throw new ConnectionIssue("内置网关的本机验证信息不可用，已停止。");
                endpoint = PickAddress(IPAddress.Loopback);
                // Browser cookies are scoped to a host, not a port. Give the
                // management page a distinct loopback host for this run.
                var ip = new byte[4];
                using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(ip);
                ip[0] = 127;
                ip[1] = (byte)(1 + ip[1] % 253);
                managementHost = new IPAddress(ip);
                admin = PickAddress(managementHost);
                adminKey = RandomCode();
                var start = new ProcessStartInfo(exe, "serve --web=" + admin) {
                    UseShellExecute = false, WorkingDirectory = home, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true
                };
                var env = start.EnvironmentVariables;
                env.Clear();
                env["SystemRoot"] = env["WINDIR"] = Environment.GetEnvironmentVariable("SystemRoot");
                env["PATH"] = Environment.SystemDirectory;
                env["USERPROFILE"] = env["HOME"] = env["LOCALAPPDATA"] = env["APPDATA"] = home;
                env["TEMP"] = env["TMP"] = Subdir(home, "tmp");
                env["CODEX_HOME"] = Subdir(home, "codex");
                env["XDG_CONFIG_HOME"] = config;
                env["XDG_CACHE_HOME"] = Subdir(home, "cache");
                env["XDG_STATE_HOME"] = Subdir(home, "state");
                env["MAGPIE_ADDR"] = endpoint;
                // NO_ACCOUNTS blocks even an explicit browser sign-in. Only
                // the separate ChatGPT profile allows file-based logins.
                if (!chat) env["MAGPIE_NO_ACCOUNTS"] = "1";
                env["MAGPIE_NO_KEYCHAIN"] = env["MAGPIE_NO_STATS"] = "1";
                env["MAGPIE_WEB_KEY"] = adminKey;
                return start;
            }
            bool OwnsEndpoint() {
                if (!Active) return false;
                var path = Path.Combine(directory, "gateway.json");
                try {
                    RejectLink(path);
                    if (!File.Exists(path)) return false;
                    var live = new JavaScriptSerializer().Deserialize<Data>(File.ReadAllText(path));
                    return Str(live, "addr") == endpoint && Number(live, "pid") == child.Id &&
                        Str(live, "version").TrimStart('v') == "0.1.7651" && !child.HasExited;
                } catch (IOException) { return false; }
                catch (Exception) { throw new ConnectionIssue("无法核对内置网关归属，已停止连接。"); }
            }
            bool chatProfile;
            public async Task Ensure(CancellationToken cancel, bool chat = false) {
                if (LocalOnly) throw new ConnectionIssue("仅本机模式不启动网关。");
#if PREVIEW
                chatProfile = chat;
                await Task.FromResult(0);
#else
                if (OwnsEndpoint() && chatProfile == chat) return;
                Dispose();
                try {
                    string exe = await Task.Run(() => Binary(), cancel);
                    cancel.ThrowIfCancellationRequested();
                    chatProfile = chat;
                    child = Process.Start(Prepare(exe, chat));
                    Attach();
                    child.BeginOutputReadLine();
                    child.BeginErrorReadLine();
                    for (int attempt = 0; attempt < 120; attempt++) {
                        cancel.ThrowIfCancellationRequested();
                        if (!Active) break;
                        if (OwnsEndpoint()) return;
                        await Task.Delay(150, cancel);
                    }
                    throw new ConnectionIssue("内置网关没有正常启动。请检查本机应用数据目录权限或重新连接。");
                } catch { Dispose(); throw; }
#endif
            }
            async Task<string> AdminCookie(CancellationToken cancel) {
                if (!OwnsEndpoint()) throw new ConnectionIssue("请先启动内置网关。");
                string origin = "http://" + admin + "/";
                string cookie;
                using (var http = new HttpClient(new HttpClientHandler {
                    AllowAutoRedirect = false, UseCookies = false, UseProxy = false, UseDefaultCredentials = false
                }) { Timeout = TimeSpan.FromSeconds(8) })
                using (var response = await http.GetAsync(origin + "?k=" + adminKey, cancel)) {
                    if ((int)response.StatusCode != 303) throw new ConnectionIssue("无法打开本机管理页。请重新启动内置网关。");
                    cookie = response.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
                    if (!Regex.IsMatch(cookie, @"^[A-Za-z0-9_.-]+=" + adminKey + @"\z"))
                        throw new ConnectionIssue("管理页未返回预期的登录信息。");
                    return cookie;
                }
            }
            async Task<Data> LoginState(string cookie, string path, bool post, CancellationToken cancel) {
                if (!chatProfile || !OwnsEndpoint()) throw new ConnectionIssue("请重新连接 ChatGPT。");
                string origin = "http://" + admin;
                using (var http = new HttpClient(new HttpClientHandler {
                    AllowAutoRedirect = false, UseCookies = false, UseProxy = false, UseDefaultCredentials = false
                }) { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 65536 })
                using (var request = new HttpRequestMessage(post ? HttpMethod.Post : HttpMethod.Get, origin + "/api/signin" + path)) {
                    request.Headers.Add("Cookie", cookie);
                    request.Headers.Add("Origin", origin);
                    if (post) request.Content = new StringContent(path == "" ?
                        "{\"agent\":\"chatgpt-api\",\"linkOnly\":true}" : "{}", Encoding.UTF8, "application/json");
                    using (var response = await http.SendAsync(request, cancel)) {
                        if (!response.IsSuccessStatusCode)
                            throw new ConnectionIssue("登录服务未就绪（HTTP " + (int)response.StatusCode + "）。请检查账号设置。");
                        if (path.EndsWith("/cancel", StringComparison.Ordinal)) return null;
                        var state = new JavaScriptSerializer().Deserialize<Data>(await response.Content.ReadAsStringAsync());
                        if (Str(state, "agent") != "chatgpt-api" || !Regex.IsMatch(Str(state, "id"), @"^[A-Za-z0-9_-]{8,64}\z") ||
                            (path != "" && path != "/" + Str(state,"id")))
                            throw new ConnectionIssue("无法核对登录请求，请重新登录。");
                        return state;
                    }
                }
            }
            public static bool OfficialLogin(string url) {
                Uri page, callback;
                if (String.IsNullOrEmpty(url) || !url.StartsWith("https://auth.openai.com/api/accounts/authorize?", StringComparison.Ordinal)
                    || !Uri.TryCreate(url, UriKind.Absolute, out page) || page.Fragment != "" ||
                    url.IndexOfAny("\r\n\"\\ ".ToCharArray()) >= 0) return false;
                var parts = page.Query.TrimStart('?').Split('&').Select(s => s.Split(new[] { '=' }, 2)).ToArray();
                if (parts.Any(p => p.Length != 2 || !Regex.IsMatch(p[0], "^[a-z_]+$")) ||
                    parts.Select(p => p[0]).Distinct().Count() != parts.Length) return false;
                var fields = parts.ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
                string redirect;
                return fields.TryGetValue("redirect_uri", out redirect) &&
                    Uri.TryCreate(redirect, UriKind.Absolute, out callback) && callback.Port > 0 &&
                    redirect == "http://127.0.0.1:" + callback.Port + "/auth/callback" &&
                    fields.ContainsKey("state") && fields.ContainsKey("nonce") && fields.ContainsKey("code_challenge") &&
                    parts.Any(p => p[0] == "code_challenge_method" && p[1] == "S256") &&
                    parts.Any(p => p[0] == "client_id" && p[1] == "dynamic_agent_client") &&
                    parts.Any(p => p[0] == "agent_name_hint" && p[1] == "magpie") &&
                    fields.ContainsKey("resource") && fields["resource"] == "https://api.openai.com/v1";
            }
            public async Task SignIn(CancellationToken cancel, Action<string> open) {
                var cookie = await AdminCookie(cancel);
                var state = await LoginState(cookie, "", true, cancel);
                string path = "/" + Str(state, "id");
                Exception failure;
                try {
                    string url = Str(state, "url");
                    if (Str(state, "state") != "waiting" || !OfficialLogin(url))
                        throw new ConnectionIssue("无法核对 OpenAI 登录地址，已停止。");
                    cancel.ThrowIfCancellationRequested();
                    open(url);
                    for (int poll = 0; poll < 300; poll++) {
                        await Task.Delay(1000, cancel);
                        state = await LoginState(cookie, path, false, cancel);
                        string status = Str(state, "state");
                        if (status == "waiting") continue;
                        if (status == "done") return;
                        throw new ConnectionIssue("未完成 ChatGPT 授权。请查看浏览器提示，确认账号可用后重新登录。");
                    }
                    throw new ConnectionIssue("等待登录超时，请重新登录。");
                } catch (Exception error) { failure = error; }
                if (OwnsEndpoint()) {
                    try { await LoginState(cookie, path + "/cancel", true, CancellationToken.None); }
                    catch (Exception) { Dispose(); }
                }
                throw failure;
            }
            // Pass a single-use loopback URL, never an administrator key, to the OS.
            public async Task OpenSetup(CancellationToken cancel, Action<string> open) {
                var cookie = await AdminCookie(cancel);
                string origin = "http://" + admin + "/";
                var listener = new TcpListener(managementHost, 0);
                try {
                    listener.Start(1);
                    string path = "/" + RandomCode();
                    string host = listener.LocalEndpoint.ToString();
                    open("http://" + host + path);
                    using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel)) {
                        timeout.CancelAfter(TimeSpan.FromSeconds(30));
                        using (timeout.Token.Register(listener.Stop))
                        using (var client = await listener.AcceptTcpClientAsync())
                        using (timeout.Token.Register(client.Close)) {
                            var stream = client.GetStream();
                            var buffer = new byte[16384];
                            string headers = "";
                            int n = 0;
                            while (n < buffer.Length && !headers.Contains("\r\n\r\n")) {
                                int take = await stream.ReadAsync(buffer, n, buffer.Length - n, timeout.Token);
                                if (take == 0) break;
                                n += take;
                                headers = Encoding.ASCII.GetString(buffer, 0, n);
                            }
                            if (!headers.StartsWith("GET " + path + " HTTP/1.1\r\n", StringComparison.Ordinal) ||
                                !headers.Contains("\r\n\r\n") || !headers.Split('\n').Any(line => String.Equals(
                                    line.Trim(), "Host: " + host, StringComparison.OrdinalIgnoreCase)) || !OwnsEndpoint())
                                throw new ConnectionIssue("管理页登录链接已失效，请重试。");
                            byte[] reply = Encoding.ASCII.GetBytes("HTTP/1.1 303 See Other\r\nLocation: " + origin +
                                "\r\nSet-Cookie: " + cookie + "; Path=/; HttpOnly; SameSite=Lax\r\nCache-Control: no-store\r\n" +
                                "Referrer-Policy: no-referrer\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                            await stream.WriteAsync(reply, 0, reply.Length, timeout.Token);
                        }
                    }
                } finally { listener.Stop(); }
            }
        }
    }
}
