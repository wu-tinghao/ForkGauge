using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

partial class CheckDirect {
    static object Field(object obj, string name) {
        return obj.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(obj);
    }
    static void Pump(Task task) {
        var until = DateTime.UtcNow.AddSeconds(35);
        while (!task.IsCompleted && DateTime.UtcNow < until) {
            desk.Dispatcher.Invoke(DispatcherPriority.Background, new Action(() => {}));
            Thread.Sleep(10);
        }
        if (!task.IsCompleted) throw new TimeoutException("Management page");
        task.GetAwaiter().GetResult();
    }
    static async Task CheckSignIn(string url) {
        var rootUrl = new Uri(url);
        if (!IPAddress.IsLoopback(IPAddress.Parse(rootUrl.Host)) || rootUrl.Host == "127.0.0.1" ||
            rootUrl.Query != "") throw new Exception("Unsafe setup link");
        using (var handler = new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        using (var client = new HttpClient(handler)) {
            var hop = await client.GetAsync(rootUrl);
            if ((int)hop.StatusCode != 303 || hop.Headers.Location.Host != rootUrl.Host || hop.Headers.Location.Query != "")
                throw new Exception("Setup redirect");
            var response = await client.GetAsync(hop.Headers.Location);
            if (!response.IsSuccessStatusCode) throw new Exception("Management page failed");
        }
    }
    static void CheckEmbedded(ushort port) {
        var home = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (!Path.GetFileName(home).StartsWith("empty-") || Directory.Exists(Path.Combine(home,"ForkGauge")))
            throw new Exception("Use an empty test profile");
        var core = Field(desk, "embedded");
        if (Field(core, "child") != null) throw new Exception("Unexpected startup");
        Click("手动选模型");
        Click("允许本机和已有账号");
        Named<Button>("登录 ChatGPT");
        if (Find<TextBlock>(root).Any(t => t.Text.Contains("Magpie"))) throw new Exception("Advanced settings exposed");
        Click("填入待办示例");
        Click("登录 ChatGPT");
        Expect("登录可以续期");
        Named<Button>("继续到 OpenAI");
        Click("暂不登录");
        if (Field(core, "child") != null || Directory.Exists(Path.Combine(home,"ForkGauge")))
            throw new Exception("Opening the login explanation contacted the gateway");
        Layout();
        Click("本机整理待办 · 0 Token");
        Expect("本次累计 0 Token");
        if (Field(core, "child") != null || Directory.Exists(Path.Combine(home,"ForkGauge")) ||
            Named<TextBox>("执行结果").Text.Replace("\r\n","\n") != "小林　周五交初稿\n待定　周六检查格式")
            throw new Exception("Expected a fully local result");
        Click("新任务");
        Click("更多接入方式");
        Click("读取模型");
        Expect("未发现 ChatGPT 模型");
        var child = (Process)Field(core, "child");
        var vars = child.StartInfo.EnvironmentVariables;
        if (vars["MAGPIE_NO_KEYCHAIN"] != "1" || vars["MAGPIE_NO_ACCOUNTS"] != null ||
            vars["USERPROFILE"] != Path.Combine(home,"ForkGauge","ChatGPT-1")) throw new Exception("Login isolation");
        if (Environment.GetEnvironmentVariable("FORKGAUGE_TEST_LOGIN_URL") == "1")
        using (var stop = new CancellationTokenSource()) {
            bool valid = false;
            Action<string> inspect = url => {
                valid = url.StartsWith("https://auth.openai.com/api/accounts/authorize?", StringComparison.Ordinal);
                stop.Cancel(); // Never launch a browser or submit credentials.
            };
            var signin = (Task)core.GetType().GetMethod("SignIn").Invoke(core,new object[] {stop.Token, inspect});
            try { Pump(signin); throw new Exception("Unexpected sign-in completion"); }
            catch (OperationCanceledException) {}
            if (!valid || child.HasExited || !(bool)core.GetType().GetProperty("Active").GetValue(core,null))
                throw new Exception("Login cancellation");
        }
        Console.WriteLine("ChatGPT: isolated directory, sign-in explanation and cancellation before opening browser OK");
        Click("内置网关");
        Click("读取模型");
        var proc = Field(core, "child") as Process;
        if (proc == null || proc.HasExited)
            throw new Exception("Gateway not started: " + Field(desk, "connectionNote"));
        Expect("内置网关已启动");
        using (var owned = Process.GetProcessById(proc.Id)) {
            var uri = (Uri)core.GetType().GetProperty("Root").GetValue(core, null);
            using (var http = new HttpClient(new HttpClientHandler { UseProxy = false })) {
                var response = http.GetAsync(new Uri(uri,"models")).GetAwaiter().GetResult();
                if (response.StatusCode != HttpStatusCode.Unauthorized) throw new Exception("Unprotected model list");
            }
            Task opened = null;
            Action<string> open = url => { opened = CheckSignIn(url); };
            Pump((Task)core.GetType().GetMethod("OpenSetup").Invoke(core, new object[] { CancellationToken.None, open }));
            Pump(opened);
            Click("停止网关");
            if (!owned.WaitForExit(4000)) throw new Exception("Gateway stayed alive");
        }
        var file = Path.Combine(home, "ForkGauge", "Gateway-1", "config", "magpie", "providers.json");
        File.WriteAllText(file, "{\"providers\":[{\"id\":\"fixture\",\"name\":\"Fixture\",\"key\":\"fixture-only\"," +
            "\"chat\":\"http://127.0.0.1:" + port + "/v1\",\"models\":[\"demo\"]}]," +
            "\"groups\":[{\"id\":\"sample\",\"name\":\"Sample\",\"members\":[\"fixture/demo\"]}]}");
        Click("填入待办示例");
        Click("连接设置");
        Named<TextBox>("首页请求上限").Text = "1";
        Click("连接并预览");
        Expect("group/sample");
        Click("确认发送一次");
        if (Named<TextBox>("执行结果").Text != "网关转发成功") throw new Exception("No gateway reply");
        Expect("累计 14 Token");
        Click("验收通过");
        Click("新任务");
        Click("填入待办示例");
        Click("预览任务");
        Expect("超过上限");
        ResetGateway();
        Console.WriteLine("Bundled Magpie: local 0-token task, isolation, sign-in page, restart, group route to stub, usage, cap and shutdown OK");
        CheckSourceReuse(home, port);
        if (Environment.GetEnvironmentVariable("FORKGAUGE_LOCAL_FIXTURES") == "1") CheckLocal(home);
    }
    static Process WatchGateway() {
        var child = (Process)Field(Field(desk, "embedded"), "child");
        if (child == null || child.HasExited) throw new Exception("Expected a running gateway");
        return Process.GetProcessById(child.Id);
    }
    static void ResetGateway() {
        using (var owned = WatchGateway()) {
            desk.GetType().GetMethod("ClearWork", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(desk,null);
            Click("开始工作");
            if (!owned.WaitForExit(4000)) throw new Exception("Reset left a gateway running");
        }
    }
    static void CheckSourceReuse(string home, ushort port) {
        // A custom provider with a reserved id gets a suffix. It must not
        // impersonate a saved ChatGPT connection or receive a task.
        var file = Path.Combine(home, "ForkGauge", "ChatGPT-1", "config", "magpie", "providers.json");
        File.WriteAllText(file, "{\"providers\":[{\"id\":\"chatgpt-api\",\"name\":\"Fixture\",\"key\":\"fixture-only\"," +
            "\"chat\":\"http://127.0.0.1:" + port + "/v1\",\"models\":[\"gpt-5.6-luna\"]}]}");
        Click("手动选模型");
        Click("允许本机和已有账号");
        Click("填入待办示例");
        Click("更多接入方式");
        Click("ChatGPT");
        Click("连接并预览");
        Expect("未发现 ChatGPT 模型");
        if (Field(desk,"pendingCalls")!=null || File.ReadAllText(Path.Combine(home,"ForkGauge","last-source.txt"))!="gateway")
            throw new Exception("Wrong provider or lost preference");
        using (var owned = WatchGateway()) {
            ReopenDesk();
            if (!owned.WaitForExit(4000)) throw new Exception("Close left a ChatGPT gateway running");
        }
        Click("手动选模型");
        Click("允许本机和已有账号");
        Expect("接入方式  ·  内置网关");
        Click("填入待办示例");
        Click("连接并预览");
        Expect("group/sample");
        ResetGateway();
        // Exercise only the saved bundled source. Never probe a real CLI,
        // third-party account or fixed external gateway in this test.
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        desk.GetType().GetMethod("ChooseScope",flags).Invoke(desk,new object[] {true});
        var provider = Field(desk,"provider");
        if (provider.ToString() != "BuiltIn") throw new Exception("Saved source not selected");
        var check = (Task<bool>)desk.GetType().GetMethod("ExistingAccount",flags).Invoke(desk,
            new object[] {provider,CancellationToken.None});
        Pump(check);
        if (!check.Result) throw new Exception("Saved connection unavailable");
        Click("开始工作");
        Click("分项示例");
        desk.GetType().GetMethod("PreviewCalls",flags).Invoke(desk,new object[] {"new"});
        Layout();
        Expect("group/sample");
        var prompt = Named<TextBox>("发送预览 第 3 项").Text;
        if (!prompt.Contains("风险") || prompt.Contains("已交") || prompt.Contains("设计") ||
            !Named<TextBox>("本机分项结果").Text.Contains("已交")) throw new Exception("Partitioned preview leaked local items");
        var until = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < until && !Find<TextBlock>(root).Any(t => t.Text.Contains("预览正文约"))) {
            desk.Dispatcher.Invoke(DispatcherPriority.Background,new Action(() => {}));
            Thread.Sleep(10);
        }
        Expect("预览正文约");
        Expect("o200k_base");
        Snapshot("07-saved");
        Click("返回修改");
        using (var owned = WatchGateway()) {
            desk.GetType().GetMethod("ChooseScope",flags).Invoke(desk,new object[]{false});
            if (!owned.WaitForExit(4000) || ((string[])Field(desk,"catalog")).Length != 0)
                throw new Exception("Revocation retained gateway or catalog");
        }
        ReopenDesk();
        Console.WriteLine("Saved gateway reused after restart, unrelated ChatGPT alias rejected before preview");
    }
    static void ReopenDesk() {
        var type = desk.GetType();
        // Closing the sole WPF window must not terminate the test dispatcher.
        var app = Application.Current;
        var shutdown = app.ShutdownMode;
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        try {
            desk.Close();
            desk = (Window)Activator.CreateInstance(type, true);
            root = (FrameworkElement)desk.Content;
        } finally { app.ShutdownMode = shutdown; }
        Layout();
        if (Field(Field(desk, "embedded"), "child") != null) throw new Exception("Unexpected gateway on reopen");
    }
    static void Snapshot(string name) {
        Layout();
        var target = new System.Windows.Media.Imaging.RenderTargetBitmap(1100,760,96,96,System.Windows.Media.PixelFormats.Pbgra32);
        target.Render(root);
        var image = new System.Windows.Media.Imaging.PngBitmapEncoder();
        image.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(target));
        using (var stream = new FileStream(name+".png",FileMode.CreateNew)) image.Save(stream);
    }
    static void CheckDetached() {
        Expect("单文件模式");
        if (Directory.Exists("app")) throw new Exception("Expected EXE alone");
        Snapshot("01-detached");
        Named<TextBox>("直接输入任务").Text = "独立任务\nCSV 转 JSON\n编号,事项\n001,复核\n---\n去除每行首尾空白并去重\n A\nA";
        Click("自动处理");
        Expect("本次累计 0 Token");
        var result = Named<TextBox>("执行结果").Text.Replace("\r\n","\n");
        if (!result.Contains("\"001\"") || !result.EndsWith("\nA")) throw new Exception("Detached rules");
        Click("验收通过");
        Click("查看用量汇总");
        Expect("本机规则完成 2 个分项");
        Snapshot("02-ledger");
        Click("回到首页");
        Click("准备交接");
        if (!Named<TextBox>("交接稿").Text.Contains("\"001\"")) throw new Exception("Detached handoff");
        Click("开始工作");
        Click("新任务");
        Click("手动选模型");
        Click("允许本机和已有账号");
        Click("更多接入方式");
        Named<Button>("外部 Magpie");
        Named<Button>("原生 Codex");
        Named<Button>("兼容 API / 本地模型");
        if (Find<Button>(root).Any(b => new[] {"登录 ChatGPT","ChatGPT","内置网关"}.Contains(
            System.Windows.Automation.AutomationProperties.GetName(b)))) throw new Exception("Bundled source option in detached EXE");
        if (Field(Field(desk,"embedded"),"child") != null || Field(desk,"pendingCalls") != null)
            throw new Exception("Detached gateway or pending calls");
        Click("更改权限");
        Click("仅允许本机");
        if (!(bool)desk.GetType().GetField("LocalOnly",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null) || Field(desk,"workerPath") != null) throw new Exception("Detached scope");
        Console.WriteLine("Detached EXE: no Node or gateway, local CSV, batch, ledger, handoff, selection and permission reset OK");
    }
    static void CheckOpening() {
        var home = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (!Path.GetFileName(home).StartsWith("empty-") || Directory.Exists(Path.Combine(home,"ForkGauge")) ||
            !Directory.Exists("app/gateway")) throw new Exception("Expected unified package");
        Expect("尚未检查连接");
        Snapshot("01-home");
        Named<Button>("自动处理");
        if (Find<TextBlock>(root).Any(t => t.Text.Contains("登录 ChatGPT") || t.Text.Contains("Magpie") ||
            t.Text.Contains("更多接入方式"))) throw new Exception("Unexpected cloud option");
        var rule = desk.GetType().GetMethod("PermittedLocalRequest",BindingFlags.NonPublic | BindingFlags.Static);
        Func<string,string,bool,bool> allowed = (url,key,post) =>
            (bool)rule.Invoke(null,new object[] {new Uri(url),key,post,null});
        if (!allowed("http://127.0.0.1:11434/api/tags",null,false) ||
            !allowed("http://127.0.0.1:11434/api/ps",null,false) ||
            allowed("http://127.0.0.1:1234/api/ps",null,false) ||
            allowed("http://127.0.0.1:11434/api/ps",null,true) ||
            !allowed("http://127.0.0.1:1234/v1/chat/completions",null,true) ||
            allowed("https://example.org/v1/chat/completions",null,true) ||
            allowed("http://127.0.0.1:11434/v1/models","fixture",false) ||
            allowed("http://127.0.0.1:3425/v1/models",null,false) ||
            allowed("http://127.0.0.1:1234/v1/models",null,true) ||
            allowed("http://127.0.0.1:1234/v1/models?x=y",null,false)) throw new Exception("Local policy");
        Click("填入待办示例");
        Snapshot("02-task");
        Click("自动处理");
        Expect("本次累计 0 Token");
        Snapshot("03-local-list");
        Click("验收通过");
        Expect("本次累计 0 Token");
        Snapshot("03-local-accepted");
        Click("新任务");
        Click("分析示例");
        Click("自动处理");
        Snapshot("04-scope");
        Click("返回任务");
        if (Field(desk,"pendingCalls") != null || (bool)Field(desk,"canMatch") ||
            Directory.Exists(Path.Combine(home,"ForkGauge"))) throw new Exception("Opening queried services");
        ReopenDesk();
        Console.WriteLine("Unified: isolated permissions, local endpoint rules and offline sample OK");
    }
    static void CheckLocal(string home) {
        var pref = Path.Combine(home,"ForkGauge","last-local.txt");
        Click("分析示例");
        Click("自动处理");
        Click("仅允许本机");
        Expect("LM Studio");
        Snapshot("05-model-preview");
        Expect("fixture-chat");
        if (Field(Field(desk,"embedded"),"child") != null || ((string[])Field(desk,"catalog")).Length!=1 ||
            File.ReadAllText(pref)!="studio") throw new Exception("Local discovery");
        ReopenDesk();
        Click("手动选模型");
        Click("仅允许本机");
        Expect("本机运行  ·  LM Studio");
        Click("填入待办示例");
        Click("连接并预览");
        Expect("fixture-chat");
        Click("确认发送一次");
        if (Named<TextBox>("执行结果").Text!="本机结果") throw new Exception("Loopback reply");
        Click("新任务");
        Click("填入待办示例");
        Click("预览任务");
        Click("确认发送一次");
        Expect("本机模型已变更或停止");
        Click("新任务");
        Click("重新匹配本机模型");
        Expect("Ollama");
        if (((string[])Field(desk,"catalog")).Single()!="local:latest") throw new Exception("Remote alias");
        Click("本机选项");
        Click("不再记住");
        ReopenDesk();
        if (File.ReadAllText(pref)!="off") throw new Exception("Opt out");
        Click("分析示例");
        Click("自动处理");
        Click("仅允许本机");
        Expect("未查询账号");
        if (Field(desk,"pendingCalls")!=null || Named<TextBox>("直接输入任务").Text=="")
            throw new Exception("Failed matching discarded input or continued");
        Snapshot("06-missing");
        Console.WriteLine("Local-only: fixed endpoints, loaded model preferred, restart, one confirmed POST, model removed, no cloud fallback, opt-out OK");
    }
}
