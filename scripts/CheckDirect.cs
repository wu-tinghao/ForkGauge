// Off-screen test driver for an unpacked, non-PREVIEW build. The server is
// started on loopback by check-direct.mjs. No real provider is selected here.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

partial class CheckDirect {
    static Window desk;
    static FrameworkElement root;

    static IEnumerable<T> Find<T>(DependencyObject parent) where T : DependencyObject {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++) {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T) yield return (T)child;
            foreach (var item in Find<T>(child)) yield return item;
        }
    }
    static T Named<T>(string label) where T : DependencyObject {
        // The page action follows the sidebar entry if they share a label.
        var item = Find<T>(root).LastOrDefault(c => AutomationProperties.GetName(c) == label);
        if (item == null) throw new Exception("Missing control: " + label);
        return item;
    }
    static void Layout() {
        root.Measure(new Size(1100, 760));
        root.Arrange(new Rect(0, 0, 1100, 760));
        root.UpdateLayout();
    }
    static void Click(string name) {
        var button = Named<Button>(name);
        if (!button.IsEnabled) throw new Exception("Disabled: " + name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var job = desk.GetType().GetField("directJob", BindingFlags.NonPublic | BindingFlags.Instance);
        var until = DateTime.UtcNow.AddSeconds(210);
        while (job.GetValue(desk) != null && DateTime.UtcNow < until) {
            desk.Dispatcher.Invoke(DispatcherPriority.Background, new Action(() => {}));
            Thread.Sleep(5);
        }
        if (job.GetValue(desk) != null) throw new TimeoutException(name);
        Layout();
    }
    static void Expect(string text) {
        if (!Find<TextBlock>(root).Any(c => c.Text.Contains(text))) throw new Exception("Missing: " + text);
    }
    static void CompareMockRoutes(ushort port) {
        ReopenDesk();
        Click("手动选模型");
        Click("允许本机和已有账号");
        Click("更多接入方式");
        Click("外部 Magpie");
        Click("连接设置");
        Named<TextBox>("端口").Text = port.ToString();
        Layout();
        Click("连接 Magpie");
        Named<ComboBox>("使用模型").SelectedItem = "codex/gpt-5.6-luna";
        const string task = "翻译成中文，保持编号 FG-D7。FG-D7 ships on Friday.";
        Named<TextBox>("直接输入任务").Text = task;
        Layout();
        Click("预览任务");
        string wire = Named<TextBox>("发送预览 执行").Text;
        if (!wire.EndsWith(task)) throw new Exception("Missing task in preview");
        Click("确认发送一次");
        Click("验收通过");
        Click("设为参照");
        Click("新任务");
        Named<TextBox>("直接输入任务").Text = task;
        Layout();
        Click("预览任务");
        Click("改用同名文本通道预览");
        if (Named<TextBox>("发送预览 执行").Text != wire) throw new Exception("Changed prompt");
        Expect("chatgpt-api/gpt-5.6-luna");
        Click("恢复 Codex 预览");
        Click("改用同名文本通道预览");
        Click("确认发送一次");
        if (Named<TextBox>("执行结果").Text != "FG-D7 将于周五发货。") throw new Exception("Changed reply");
        Click("验收通过");
        Click("任务难度与验收标准一致，比较");
        Expect("同一发送正文、同名型号");
        Expect("未缓存 128 → 96");
        Console.WriteLine("Synthetic route pair: exact same user message and accepted reply, separate sessions, no submission on undo OK");
    }
    [STAThread]
    static int Main(string[] args) {
        var application = new Application();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        try {
            var type = Assembly.LoadFrom("ForkGauge.exe").GetType("ForkGauge.Desk", true);
            desk = (Window)Activator.CreateInstance(type, true);
            root = (FrameworkElement)desk.Content;
            Layout();
            bool detached = args.Single() == "detached";
            if ((bool)Field(desk,"compactInstall") != detached) throw new Exception("Unexpected install mode");
            if (detached) { CheckDetached(); return 0; }
            var port = UInt16.Parse(args.Single());
            CheckOpening();
            CheckEmbedded(port);
            ReopenDesk();
            Click("手动选模型");
            Click("允许本机和已有账号");
            Click("填入待办示例");
            Click("更多接入方式");
            Click("外部 Magpie");
            Click("连接设置");
            Named<TextBox>("端口").Text = port.ToString();
            Layout();
            Click("连接并预览");
            Expect("group/fixture");
            Click("返回修改");
            Click("预览任务");
            if (!Named<TextBox>("发送预览 执行").Text.Contains("小林周五交初稿")) throw new Exception("Preview changed");
            Click("确认发送一次");
            if (!Named<TextBox>("执行结果").Text.Contains("小林")) throw new Exception("Reply lost");
            Expect("累计 60 Token");
            Click("验收通过");
            Click("查看用量汇总");
            Expect("每项通过的成果 60 Token");
            Click("开始工作");
            Click("准备交接");
            if (!Named<TextBox>("交接稿").Text.Contains("已验收的结果")) throw new Exception("Missing handoff");
            Click("开始工作");
            Click("新任务");
            Click("准备交接");
            Click("带到首页接续");
            Click("兼容 API / 本地模型");
            Named<TextBox>("API 地址").Text = "http://127.0.0.1:" + port + "/v1";
            Layout();
            Find<TextBox>(Named<ComboBox>("使用模型")).Single().Text = "local:fixture";
            Click("预览任务");
            Expect("local:fixture");
            Click("确认发送一次");
            if (!Named<TextBox>("执行结果").Text.Contains("交接已核对")) throw new Exception("Second result");
            Click("验收通过");
            Click("查看用量汇总");
            Expect("已知用量 120 Token");
            Console.WriteLine("Portable WPF: preview, back, send, accept, ledger, handoff, custom model, second acceptance OK");
            CompareMockRoutes(port);
            CheckProjects();
            return 0;
        } catch (Exception error) {
            Console.Error.WriteLine(error);
            return 1;
        } finally {
            if (desk != null) desk.Close();
            application.Shutdown();
        }
    }
}
