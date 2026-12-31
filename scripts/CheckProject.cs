// Exercises the real packaged WPF event bindings with an isolated synthetic
// profile. No project, token counters or provider settings from the user.
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Web.Script.Serialization;

partial class CheckDirect {
    static void WaitProject(Func<bool> ready) {
        DateTime end=DateTime.UtcNow.AddSeconds(20);
        while (!ready() && DateTime.UtcNow < end) {
            desk.Dispatcher.Invoke(DispatcherPriority.Background,new Action(()=>{}));
            Thread.Sleep(10);
        }
        Layout();
        if (!ready()) throw new Exception("Project timeout: " + Field(desk,"feedback") + " / " + Field(desk,"waiting"));
    }
    static void OpenProjectWindow() {
        ReopenDesk();
        desk.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        WaitProject(()=>!(bool)Field(desk,"liveBusy"));
    }
    static void CheckProjects() {
        var json=new JavaScriptSerializer();
        string baseDir = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (!Path.GetFileName(baseDir).StartsWith("empty-") ||
            !String.Equals(Path.GetDirectoryName(baseDir),Directory.GetCurrentDirectory(),StringComparison.OrdinalIgnoreCase))
            throw new Exception("Expected a disposable extraction");
        string profile=Path.Combine(baseDir,"ledger");
        if (Directory.Exists(profile)) throw new Exception("Profile must be fresh");
        string source=Path.Combine(profile,"sessions"), archive=Path.Combine(profile,"archived_sessions"),
            first=Path.Combine(profile,"A","shared"), second=Path.Combine(profile,"B","shared");
        foreach (var d in new[]{source,archive,first,second}) Directory.CreateDirectory(d);
        foreach (var key in new[]{"CODEX_HOME","LOCALAPPDATA","APPDATA","USERPROFILE"})
            Environment.SetEnvironmentVariable(key,profile);
        const string id="00000000-0000-4000-8000-000000000001";
        const string other="00000000-0000-4000-8000-000000000002";
        Environment.SetEnvironmentVariable("CODEX_THREAD_ID",id);
        var u=new { input_tokens=150,cached_input_tokens=40,output_tokens=50,total_tokens=200 };
        var records=new object[]{
            new { type="session_meta",payload=new {id,cwd=first} },
            new { type="token_usage_record",payload=new { response_id="test-usage",usage=u,thread_token_usage=u } },
            new { type="event_msg",payload=new {type="token_count",info=new {last_token_usage=u,total_token_usage=u}} }
        };
        string session=String.Join("\n",records.Select(r=>json.Serialize(r)))+"\n";
        string name="rollout-"+id+".jsonl";
        File.WriteAllText(Path.Combine(source,name),session);
        File.WriteAllText(Path.Combine(archive,name),session);
        string foreign=Path.Combine(source,"rollout-"+other+".jsonl");
        File.WriteAllText(foreign,session.Replace(id,other).Replace(@"\\A\\",@"\\B\\").Replace("test-usage","foreign"));
        OpenProjectWindow();
        if (Directory.Exists(Path.Combine(profile,"ForkGauge")) || Field(desk,"grant")!=null) throw new Exception("Silent enrollment");
        Click("查找项目");
        WaitProject(()=>root.IsEnabled && Field(desk,"projectPicker")!=null);
        Expect(first);
        Click("授权所选项目");
        WaitProject(()=>!(bool)Field(desk,"liveBusy") && Field(desk,"projectStats")!=null);
        Expect("200 Token");
        Click("项目详情");
        Expect("折叠副本 1");
        Click("返回开始工作");
        Named<TextBox>("直接输入任务").Text="逐行去重\n独立数据\n独立数据\n第二行";
        Click("自动处理");
        Click("验收通过");
        WaitProject(()=>Find<TextBlock>(root).Any(c=>c.Text.Contains("正文约")));
        Expect("本机处理 1 项");
        OpenProjectWindow();
        Expect("200 Token");
        Expect("本机处理 1 项");
        var cwd=Directory.GetCurrentDirectory();
        Environment.SetEnvironmentVariable("CODEX_THREAD_ID",null);
        try {
            Directory.SetCurrentDirectory(second);
            OpenProjectWindow();
            Expect("启动目录与授权项目不同");
            if ((bool)Field(desk,"tracking") || Field(desk,"session")!=null) throw new Exception("Different launch project");
        } finally { Directory.SetCurrentDirectory(cwd); }
        OpenProjectWindow();
        Expect("200 Token");
        Click("项目详情");
        Click("暂停项目");
        OpenProjectWindow();
        Expect("已暂停");
        if (Field(desk,"monitor")!=null) throw new Exception("Background reader on pause");
        Click("项目详情");
        Click("恢复项目");
        WaitProject(()=>!(bool)Field(desk,"liveBusy"));
        Expect("200 Token");
        Click("项目详情");
        Click("撤销授权");
        OpenProjectWindow();
        if (Field(desk,"grant")!=null || Field(desk,"session")!=null || (bool)Field(desk,"tracking"))
            throw new Exception("Grant survived revocation");
        Console.WriteLine("Packaged project: consent, automatic discovery, duplicate archive, scoped totals, same-name sibling, local savings, reopen, launch mismatch, pause and revoke OK");
        // Exercise actual checkbox events and the real three-second timer.
        // No call into private selection logic or a simulated UI controller.
        Func<string> active = ()=>{
            var item=Field(desk,"grant");
            return item==null ? "" : (string)item.GetType().GetField("Directory").GetValue(item);
        };
        Action<string> user = file=>File.AppendAllText(file,json.Serialize(new {
            timestamp=DateTime.UtcNow.ToString("o"),type="event_msg",payload=new {type="user_message",message="synthetic-only"}
        })+"\n");
        File.WriteAllText(foreign,File.ReadAllText(foreign).Replace(":150",":300").Replace(":200",":350"));
        user(Path.Combine(source,name));
        Click("查找项目");
        WaitProject(()=>root.IsEnabled && Field(desk,"projectPicker")!=null);
        Named<CheckBox>(first).IsChecked=true;
        Named<CheckBox>(second).IsChecked=true;
        Expect("已选 2 个新项目");
        Click("授权所选项目");
        WaitProject(()=>!(bool)Field(desk,"liveBusy") && active()==first && Field(desk,"projectStats")!=null);
        Expect("200 Token");
        Expect("本机处理 1 项");
        Expect("已授权 2 个项目");
        OpenProjectWindow();
        Expect("已授权 2 个项目");
        var editor=Named<TextBox>("直接输入任务");
        editor.Text="暂存的本机任务";
        user(foreign);
        WaitProject(()=>Equals(Field(desk,"projectBasis"),"deferred"));
        if (active()!=first || editor.Text!="暂存的本机任务") throw new Exception("Switched during editing");
        editor.Text="";
        WaitProject(()=>active()==second && !(bool)Field(desk,"liveBusy"));
        Expect("350 Token");
        Expect("本机处理 0 项");
        Expect("跟随新的用户输入");
        Click("项目详情");
        Expect("200 Token");
        Expect("350 Token");
        Click("固定当前项目");
        WaitProject(()=>!(bool)Field(desk,"liveBusy"));
        user(Path.Combine(source,name));
        OpenProjectWindow();
        Expect("手动固定");
        if (active()!=second) throw new Exception("Manual selection lost on restart");
        Click("项目详情");
        Click("恢复自动切换");
        WaitProject(()=>active()==first && !(bool)Field(desk,"liveBusy"));
        Click("返回开始工作");
        Expect("200 Token");
        Expect("本机处理 1 项");
        try {
            Directory.SetCurrentDirectory(second);
            OpenProjectWindow();
            if (active()!=second) throw new Exception("Authorized launch project not selected");
            Expect("按启动目录定位");
        } finally { Directory.SetCurrentDirectory(cwd); }
        Click("项目详情");
        Click("撤销此项目"); // Last button belongs to the inactive project.
        WaitProject(()=>!(bool)Field(desk,"liveBusy"));
        Expect("已授权 1 个项目");
        if (active()!=second) throw new Exception("Wrong grant revoked");
        Click("项目详情");
        Click("撤销授权");
        OpenProjectWindow();
        if (active()!="" || Field(desk,"monitor")!=null) throw new Exception("Unexpected enrollment");
        Console.WriteLine("Packaged multi-project: two checkboxes, one consent, reopen, timer, draft protection, A-B-A, history, manual pin, authorized launch and per-project revoke OK");
    }
}
