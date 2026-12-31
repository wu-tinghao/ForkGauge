using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using System.Reflection;
using Data = System.Collections.Generic.Dictionary<string,object>;

[assembly: AssemblyTitle("ForkGauge")]
[assembly: AssemblyVersion("0.2.0.12")]
[assembly: AssemblyInformationalVersion("0.2.0-alpha.13")]

namespace ForkGauge {
    partial class Desk : Window {
        static readonly string WindowKey = Guid.NewGuid().ToString("N");
        static readonly string AppFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app");
        static readonly string Folder = Directory.Exists(AppFolder) ? AppFolder : AppDomain.CurrentDomain.BaseDirectory;
        // The same executable can be carried on its own. A detached copy
        // must not search PATH for a runtime or load unrelated JS from cwd.
        readonly bool compactInstall;
        static readonly string[] Pages = { "对话概览", "检查对话", "有效产出", "协作策略", "工具与预算", "开始工作", "精简日志", "准备交接", "安排协作" };
        static readonly string[] Icons = { "\uE80F", "\uE9D9", "\uE9F9", "\uE8F1", "\uE713", "\uE80F", "\uE8FD", "\uE8C8", "\uE716" };
        readonly Grid surface = new Grid();
        readonly StackPanel body = new StackPanel();
        readonly ScrollViewer scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Data tools, presets, session, burn, harness, productivity, comparison, advice, schedule, sample;
        readonly Dictionary<string,Data> examples = new Dictionary<string,Data>();
        readonly Dictionary<string,Data> imported = new Dictionary<string,Data>();
        bool observeOnly, estimates, frozen;
        Data reference;
        string sessionKey, referenceKey;
        bool comparable, triedAdvice;
        string referenceAction;
        string feedback, accepted = "", minutes = "", budgetText = "";
        string first = "", second = "", overhead = "", delta = "";
        bool confirmed, fromExample;
        int page, relation = 3;
        string workMode = "balanced";
        long? budget;
        readonly Dictionary<string,string> scopes = new Dictionary<string,string>();

        static Data Map(Data item, string key) { return item != null && item.ContainsKey(key) ? item[key] as Data : null; }
        static IEnumerable<Data> Rows(Data item, string key) {
            return ((System.Collections.IEnumerable)item[key]).Cast<Data>();
        }
        static string Str(Data item, string key) {
            return item == null || !item.ContainsKey(key) || item[key] == null ? "" : Convert.ToString(item[key], CultureInfo.InvariantCulture);
        }
        static long? Number(Data item, string key) {
            return Str(item, key) == "" ? (long?)null : Convert.ToInt64(item[key]);
        }
        static string N(object value) {
            return value == null ? "—" : Convert.ToDouble(value).ToString("#,##0.##", CultureInfo.InvariantCulture);
        }
        static bool Flag(Data item, string key) { return item != null && item.ContainsKey(key) && object.Equals(item[key], true); }

        static ProcessStartInfo EngineConfig(bool watch) {
            var node = Path.Combine(Folder, "runtime", "node.exe");
            if (Folder == AppFolder && !File.Exists(node)) throw new FileNotFoundException();
            if (!File.Exists(node))
                node = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs", "node.exe");
            if (!File.Exists(node)) {
                node = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')
                    .Where(dir => dir.Length > 2 && dir[1] == ':' && dir[2] == '\\')
                    .Select(dir => Path.Combine(dir, "node.exe")).FirstOrDefault(File.Exists);
            }
            if (node == null) throw new FileNotFoundException();
            var config = new ProcessStartInfo(node, watch ? "src/workbench.mjs --watch" : "src/workbench.mjs") {
                UseShellExecute = false, WorkingDirectory = Folder, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            config.EnvironmentVariables.Clear();
            config.EnvironmentVariables["FORKGAUGE_WINDOW"] = WindowKey;
            foreach (var key in new[] { "SystemRoot", "WINDIR", "USERPROFILE", "LOCALAPPDATA", "APPDATA", "CODEX_HOME", "CODEX_THREAD_ID" }) {
                var value = Environment.GetEnvironmentVariable(key);
                if (!String.IsNullOrWhiteSpace(value)) config.EnvironmentVariables[key] = value;
            }
            return config;
        }

        static Data Engine(object message, bool meter = false) {
            var serializer = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
            var config = EngineConfig(false);
            if (meter) {
                config.EnvironmentVariables.Clear();
                config.EnvironmentVariables["SystemRoot"] = Environment.GetEnvironmentVariable("SystemRoot");
                config.Arguments = "--permission --allow-fs-read=src/text-meter.mjs --allow-fs-read=vendor/gpt-tokenizer/ src/text-meter.mjs";
            }
            using (var process = Process.Start(config)) {
                var output = process.StandardOutput.ReadToEndAsync();
                var errors = process.StandardError.ReadToEndAsync();
                byte[] bytes = Encoding.UTF8.GetBytes(serializer.Serialize(message));
                process.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                process.StandardInput.Close();
                if (!process.WaitForExit(meter ? 5000 : 90000)) {
                    process.Kill();
                    throw new TimeoutException();
                }
                Task.WaitAll(output, errors);
                if (process.ExitCode != 0) throw new InvalidDataException();
                return serializer.Deserialize<Data>(output.Result);
            }
        }

        [STAThread]
        public static int Main(string[] args) {
#if PREVIEW
            if (args.Length == 1 && args[0] == "--fixture-agent") return FixtureAgent();
#endif
            var app = new Application();
            try {
                var desk = new Desk();
#if PREVIEW
                return desk.Check(args);
#else
                app.Run(desk);
                return 0;
#endif
            } catch (Exception error) {
#if PREVIEW
                Console.Error.WriteLine(error);
#else
                MessageBox.Show("无法启动。请完整解压便携包，并把程序和 app 文件夹放在一起。使用源码版时需要 Node.js 22 或更高版本。\n" + error.GetType().Name, "ForkGauge");
#endif
                return 1;
            }
        }

        Desk() {
            Title = WindowTitle;
            Width = Math.Min(1130, SystemParameters.WorkArea.Width * .95);
            Height = Math.Min(810, SystemParameters.WorkArea.Height * .94);
            MinWidth = 900;
            MinHeight = 585;
            FontFamily = Face;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Paint(Wash);
            surface.Background = Background;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            Content = surface;
            surface.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(182) });
            surface.ColumnDefinitions.Add(new ColumnDefinition());
            scroll.Content = body;
            compactInstall = !File.Exists(Path.Combine(Folder,"src","workbench.mjs")) ||
                (Folder == AppFolder ? !File.Exists(Path.Combine(Folder,"runtime","node.exe")) :
                 !File.Exists(Path.Combine(Folder,"desktop","Desk.cs")) || !File.Exists(Path.Combine(Folder,"package.json")));
            if (!compactInstall) {
                try {
                    var ready = Engine(new { action = "boot" });
                    tools = Map(ready, "tools");
                    presets = Map(ready, "choices");
                    sample = Map(ready, "session");
                } catch (IOException) { compactInstall = true; }
                  catch (System.ComponentModel.Win32Exception) { compactInstall = true; }
                  catch (TimeoutException) { compactInstall = true; }
                  catch (InvalidDataException) { compactInstall = true; }
            }
            SetSession(null);
            expiry.Tick += (sender, args) => ForgetAnswer();
            secretBox.PasswordChanged += (sender, args) => {
                ForgetAnswer();
                if (catalog.Length > 0 || limitedKey.HasValue || connectionError)
                    ResetModelChoices(ViaMagpie(provider) ? "密钥已更换，请重新连接。" : "密钥已更换，请重新连接或填写模型名。");
            };
            liveTimer.Tick += (sender, args) => LiveTick();
#if !PREVIEW
            Loaded += (sender, args) => RestoreProject();
#endif
            Closed += (sender, args) => { StopLive(); ReleaseGrant(); StopWorker(); CloseDirect(); };
            DragOver += (sender, args) => {
                args.Effects = args.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
                args.Handled = true;
            };
            AllowDrop = true;
            Drop += (sender, args) => {
                var files = args.Data.GetData(DataFormats.FileDrop) as string[];
                if (worker == null && directJob == null && surface.IsEnabled && files != null) LoadFiles(files);
            };
            LocalOnly = true;
            allowLlama = false;
            provider = Provider.Local;
            ShowPage(5);
        }

        void SetSession(Data next) {
            editingFlow = false;
            flowText = null;
            session = next;
            draftRequest = null;
            sessionKey = Str(next, "matchKey");
            if (sessionKey == "") sessionKey = null;
            frozen = false;
            comparable = triedAdvice = false;
            productivity = null;
            accepted = minutes = "";
            confirmed = false;
        }
        void ShowPage(int next) {
            feedback = null;
            if (next != 5) projectPicker = null;
            if (next != page) additionalFiles = false;
            if (next != 5) explainLogin = permissionPage = false;
            if (next != 1 && next != 7) recent = null;
            page = next;
            Draw();
            scroll.ScrollToTop();
        }
        void Fail(string message) {
            feedback = message;
            Draw();
            scroll.ScrollToTop();
        }
        async void Request(object request, string error, Action<Data> complete) {
            if (compactInstall) { Fail("离线分析需要完整的 app 目录。当前任务已保留。"); return; }
            if (!surface.IsEnabled) return;
            surface.IsEnabled = false;
            Title = "ForkGauge   /   正在本地分析…";
            try {
                var result = await Task.Run(() => Engine(request));
                complete(result);
            } catch (Exception) {
                Fail(error);
            } finally {
                Title = WindowTitle;
                surface.IsEnabled = true;
            }
        }
        void Choose(bool log) {
            var file = new OpenFileDialog {
                Title = log ? "选择一份 Codex 会话，仅在本地分析" : "打开用量报告、工作流或配对记录",
                Filter = log ? "Codex 会话 (*.jsonl)|*.jsonl" : "JSON 文件 (*.json)|*.json",
                Multiselect = !log, CheckFileExists = true, AddExtension = false, RestoreDirectory = true
            };
            if (log) {
                var home = Environment.GetEnvironmentVariable("CODEX_HOME") ??
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
                var folder = Path.Combine(home, "sessions");
                if (folder.Length > 3 && folder[1] == ':' && Directory.Exists(folder)) file.InitialDirectory = folder;
            }
            if (file.ShowDialog(this) == true) LoadFiles(file.FileNames);
        }
        static bool LocalFile(string name) {
            return name.Length > 3 && Char.IsLetter(name[0]) && name[1] == ':' && (name[2] == '\\' || name[2] == '/');
        }
        void LoadFiles(string[] paths) {
            if (paths.Length == 1) { LoadPath(paths[0]); return; }
            if (paths.Length < 2 || paths.Length > 5 || paths.Any(name => !LocalFile(name) || !name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))) {
                Fail("可拖入一份对话、一个日志，或最多五份不同来源的 JSON 报告。"); return;
            }
            if (paths.Any(IsExample) && !paths.All(IsExample)) {
                Fail("请把合成样例和自己的报告分开导入。"); return;
            }
            Request(new { action = "reports", paths },
                "未替换已有数据。请检查报告格式、合计和日期，每种工具限一份。",
                result => {
                    var sampleFiles = paths.All(IsExample);
                    examples.Clear();
                    foreach (var report in Rows(result, "reports")) {
                        if (sampleFiles) examples[Str(report, "source")] = report;
                        else StoreTool(report, "导入报告 · 以原文件范围为准");
                    }
                    ShowPage(4);
                });
        }
        void ShowExamples() {
            LoadFiles(new[] { "agent-office", "ccusage", "ccam", "codeburn", "token-harness" }
                .Select(name => Path.Combine(Folder, "examples", name + ".json")).ToArray());
        }
        void LoadPath(string path) {
            if (!LocalFile(path)) {
                Fail("请使用本机磁盘中的文件。"); return;
            }
            if (path.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase)) {
                bool draft = page == 7;
                Request(new { action = "session", path, handoff = draft, project = ProjectBinding },
                    grant == null ? "会话未载入，仍显示原数据。请选一份带 session_meta 首行的本地 Codex JSONL 文件。" :
                        "只读取授权项目的完整会话。请核对所属目录、记录格式及大小。",
                    result => LoadedSession(result, draft, new { action = "session", path, handoff = true, project = ProjectBinding }));
            } else if (path.EndsWith(".log", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) {
                OpenLog(path);
            } else if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) {
                Request(new { action = "document", path },
                    "文件未载入，仍显示原数据。支持五种工具的指定报告、工作流和配对记录，请检查格式和合计。",
                    result => {
                        if (Str(result, "kind") == "schedule") {
                            schedule = result;
                            fromExample = IsExample(path);
                            ShowPage(3);
                        } else if (Str(result, "kind") == "compare") {
                            comparison = result;
                            ShowPage(2);
                        } else SetTool(result, IsExample(path) ? "合成示例" : "导入报告 · 以原文件范围为准");
                    });
            } else Fail("支持 .log 或 .txt 日志、.jsonl 对话和 .json 用量报告。");
        }
        static bool IsExample(string path) {
            return String.Equals(Path.GetDirectoryName(path), Path.Combine(Folder, "examples"), StringComparison.OrdinalIgnoreCase);
        }
        void StoreTool(Data result, string source) {
            var key = Str(result, "source");
            if (key == "codeburn") burn = result;
            else if (key == "token-harness") harness = result;
            else imported[key] = result;
            scopes[key] = source;
        }
        void SetTool(Data result, string source) {
            examples.Clear();
            if (source == "合成示例") examples[Str(result, "source")] = result;
            else StoreTool(result, source);
            ShowPage(4);
        }
        void RefreshTool(string key) {
            bool usage = key == "codeburn";
            var details = usage ? "允许 CodeBurn 在本机扫描当前 Codex 的 sessions 和 archived_sessions 目录，汇总今天所有项目的用量？工具可能解析会话正文。"
                : "允许 Token Harness 在本机读取过去七天所有项目的已存指标？不导入新记录，不访问会话正文。";
            if (MessageBox.Show(this, details + "\n\n只读取一次。原始记录和报告不会由工作台保存。", "仅本次读取",
                MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
            Request(new { action = "tool", name = key }, "读取失败，旧快照未更新。可改为导入工具的 JSON 报告。",
                report => SetTool(report, (usage ? "今日 Codex" : "近 7 天") + " · 全项目 · " + DateTime.Now.ToString("MM/dd HH:mm")));
        }

        UIElement Rail() {
            var rail = new DockPanel();
            var logo = new System.Windows.Shapes.Path {
                Data = Geometry.Parse("M 3 4 L 3 10 Q 3 16 10 16 L 15 16 M 27 4 L 27 10 Q 27 16 20 16 L 15 16 L 15 28 M 11 5 L 15 9 L 19 5"),
                Stroke = Paint(Green), StrokeThickness = 3, StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Width = 30, Height = 32 };
            var top = Pad(Row(logo, Pad(Type("ForkGauge", 19, Ink, true), 10)), 6, 12, 0, 20);
            DockPanel.SetDock(top, Dock.Top);
            rail.Children.Add(top);
            var foot = Pad(Stack(Row(Symbol("\uE72E", Green, 14), Pad(Type("本机优先", 13, Ink), 9)),
                Pad(Type("发送前逐次确认", 12, Muted), 0, 7)), 10, 0, 0, 6);
            DockPanel.SetDock(foot, Dock.Bottom);
            rail.Children.Add(foot);
            var nav = Stack();
            foreach (int index in new List<int> { 5, 1, 6, 7, 8, 0, 2, 3, 4 }) {
                if (compactInstall && index < 5 && index != 2) continue;
                if (index == 0) {
                    nav.Children.Add(Pad(Type("用量与决策", 12, Muted, true), 12, 14, 0, 6));
                    if (session == null && !SnapshotsOnly) continue;
                }
                int target = index;
                var link = ButtonFor(Pages[index], () => Navigate(target), page == index ? White : RailFill,
                    page == index ? Green : Sub, Icons[index], page == index);
                link.HorizontalContentAlignment = HorizontalAlignment.Left;
                link.HorizontalAlignment = HorizontalAlignment.Stretch;
                link.Padding = new Thickness(12, 7, 10, 7);
                nav.Children.Add(Pad(link, 0, 0, 0, 2));
            }
            rail.Children.Add(nav);
            return new Border { Background = Paint(RailFill), Padding = new Thickness(12),
                BorderBrush = Paint(Line), BorderThickness = new Thickness(0,0,1,0), Child = rail };
        }
        void Add(FrameworkElement item) { body.Children.Add(Pad(item, 0, 0, 0, 12)); }

        void Draw() {
            projectHeadline = projectSavings = projectDetails = projectStatus = null;
            estimatesInView.Clear();
            var owner = secretBox.Parent as Decorator;
            if (owner != null) owner.Child = null;
            modelControls = previewActions = null;
            surface.Children.Clear();
            body.Children.Clear();
            var sidebar = Rail();
            sidebar.IsEnabled = worker == null && directJob == null;
            surface.Children.Add(sidebar);
            var content = new DockPanel { Margin = new Thickness(24, 16, 20, 8) };
            Grid.SetColumn(content, 1);
            surface.Children.Add(content);
            var controls = page >= 5 || compactInstall ? Row() : Row(
                    Pad(Secondary(additionalFiles ? "收起导入" : "补充导入",() => { additionalFiles = !additionalFiles; Draw(); }),0,0,8),
                    page == 4 && grant != null ? null : grant == null && !tracking && !frozen ?
                        ButtonFor("关联项目",FindProjects) : ButtonFor(tracking ? "暂停跟踪" : "恢复跟踪", ToggleLive));
            if (page >= 5 && tracking && worker == null && directJob == null) controls.Children.Add(Secondary("暂停跟踪", Freeze));
            var header = Pad(Ends(Row(Type(Pages[page], 23, Ink, true), page >= 5 || compactInstall ? null : Pad(SourceTag(), 12)), controls), 0, 0, 0, 16);
            DockPanel.SetDock(header, Dock.Top);
            content.Children.Add(header);
            var old = scroll.Parent as Panel;
            if (old != null) old.Children.Remove(scroll);
            content.Children.Add(scroll);
            if (feedback != null) Add(Note(feedback, true));
            if (additionalFiles && page < 5 && !compactInstall)
                Add(Row(Secondary("导入报告",() => Choose(false)),Pad(Secondary("选择会话",() => Choose(true)),8),
                    grant == null && !tracking ? Pad(Secondary("临时跟踪",ToggleLive),8) : null));
            if (projectPicker != null && page == 5) { ProjectChoices(); return; }
            if (page == 4 || (page == 5 && worker == null && directJob == null && !permissionPage && !explainLogin &&
                pendingCalls == null && (work == null || work.Accepted || work.Reopened))) ProjectPanel(page == 4);
            if (tracking && (grant == null || page < 4)) Add(LiveBanner());
            if (frozen && page < 5) Add(Note("跟踪已暂停，当前数字已固定。恢复跟踪会清空本次未设为参照的验收登记。"));
            if (page == 5) { StartPage(); return; }
            if (page == 6) { LogPage(); return; }
            if (page == 7) { HandoffPage(); return; }
            if (page == 8) { AgentPage(); return; }
            if (tracking && session == null && page < 4 && !(page == 1 && recent != null)) {
                Add(Secondary("停止等待，返回首页", () => { PauseProject(); ShowPage(5); })); return;
            }
            if (page == 1 && (session == null || recent != null)) { RecentPicker(false); return; }
            if (page == 0 && session == null && !SnapshotsOnly) { Add(SessionPicker()); return; }
            if (page == 0) Home();
            else if (page == 1) Diagnosis();
            else if (page == 2) Efficiency();
            else if (page == 3) Strategy();
            else Sources();
        }
    }
}
