using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Data = System.Collections.Generic.Dictionary<string,object>;

namespace ForkGauge {
    partial class Desk {
        // Project grants authorize local accounting only. They do not confer
        // permission to use a provider, log in, or send a single task.
        Data projectPicker, projectStats;
        readonly Dictionary<string,Data> currentTotals = new Dictionary<string,Data>();
        string projectNote = "", projectBasis = "", launchProject;
        bool launchMismatch, additionalFiles;
        TextBlock projectHeadline, projectSavings, projectDetails, projectStatus;
        readonly HashSet<string> chosenProjects = new HashSet<string>();
        object ProjectBinding {
            get { return grant == null ? null : new { key = grant.Key, directory = grant.Directory }; }
        }
        object WatchBinding {
            get {
                return new { key = grant.Key, directory = grant.Directory, launch = launchProject,
                    pinned = book.Pinned, stamp = book.Stamp,
                    projects = Allowed.Select(x=>new {key=x.Key,directory=x.Directory}).ToArray() };
            }
        }
        static string LaunchHint() {
            var launch = Environment.CurrentDirectory;
            if (SameFolder(launch,AppDomain.CurrentDomain.BaseDirectory) ||
                SameFolder(launch,Environment.SystemDirectory) || !UsableFolder(launch)) return null;
            return launch;
        }
        static bool SameFolder(string a,string b) {
            return !String.IsNullOrEmpty(a) && !String.IsNullOrEmpty(b) &&
                String.Equals(a.TrimEnd('\\'),b.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase);
        }
        bool HasThread { get { return !String.IsNullOrEmpty(Environment.GetEnvironmentVariable("CODEX_THREAD_ID")); } }
        void RestoreProject() {
            if (compactInstall || closed || grant != null || grantFile != null) return;
            try {
                if (!File.Exists(ProjectPath())) {
                    if (File.Exists(StorePath("Project-1.dat"))) {
                        projectNote = "发现 alpha.11 记录。重新勾选同一目录可沿用原本机累计，旧授权文件保持不变。";
                        ShowPage(5);
                    }
                    return;
                }
                OpenBook();
                if (book.Current == null) { ReleaseGrant(); return; }
                grant = Allowed.Single(p=>p.Key == book.Current);
                projectNote = projectBasis = "";
                launchProject = HasThread || book.Pinned ? null : LaunchHint();
                launchMismatch = launchProject != null && !Allowed.Any(x=>SameFolder(x.Directory,launchProject));
                if (launchMismatch) projectNote = "启动目录与授权项目不同。已停止读取，可添加项目或恢复原项目。";
                if (grant.Paused || launchMismatch) ShowPage(5);
                else StartProject();
            } catch {
                ReleaseGrant();
                grant = null;
                projectNote = "未自动读取。项目授权可能正由另一个窗口使用，或本机记录无法验证。";
                ShowPage(5);
            }
        }
        void FindProjects() {
            if (compactInstall || worker != null || directJob != null || pendingCalls != null) return;
            var launch = LaunchHint();
            Request(new { action = "projects", launch, multi = true },
                "没有列出项目。请检查本机 Codex 目录，或使用补充导入。", data => {
                    chosenProjects.Clear();
                    projectPicker = data;
                    foreach (var row in Rows(data,"items"))
                        if (Flag(row,"suggested") && !Allowed.Any(x=>x.Key == Str(row,"key"))) chosenProjects.Add(Str(row,"key"));
                    ShowPage(5);
                });
        }
        bool HasDraft {
            get {
                return work != null || pendingCalls != null || directText.Length != 0 || revision.Length != 0 ||
                    logInput.Length != 0 || notes.Length != 0 || handoffResult.Length != 0 || assignment.Length != 0 ||
                    draftAnswer.Length != 0 || reviewAnswer.Length != 0 || editingFlow || accepted.Length != 0 ||
                    minutes.Length != 0 || first.Length != 0 || second.Length != 0 || overhead.Length != 0 || delta.Length != 0;
            }
        }
        bool HoldProject {
            get {
                return HasDraft || worker != null || directJob != null || projectPicker != null || recent != null ||
                    !surface.IsEnabled || permissionPage || settings || openingSetup || signingIn || explainLogin ||
                    Keyboard.FocusedElement is PasswordBox ||
                    Keyboard.FocusedElement is TextBox && ((TextBox)Keyboard.FocusedElement).Text.Length != 0;
            }
        }
        bool ConfirmReset() {
            if (worker != null || directJob != null || pendingCalls != null) {
                Fail("请先结束本次工作或退出发送预览。"); return false;
            }
            return !HasDraft || MessageBox.Show(this,
                "项目变更将清空本窗口的任务、草稿和临时参照。已保存的项目统计会保留。继续吗？",
                "切换项目",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel) == MessageBoxResult.OK;
        }
        static ProjectState SetDirectory(ProjectState prior, string key, string directory) {
            var chosen = new ProjectState { Key=key, Directory=directory };
            if (prior != null) {
                chosen.LocalItems=prior.LocalItems; chosen.Characters=prior.Characters;
                chosen.BodyTokens=prior.BodyTokens; chosen.Unmetered=prior.Unmetered;
                chosen.Reuses=prior.Reuses; chosen.Joined=prior.Joined; chosen.History=prior.History;
            }
            return chosen;
        }
        void AuthorizeSelection() {
            if (projectPicker == null) return;
            var selected = Rows(projectPicker,"items").Where(x=>chosenProjects.Contains(Str(x,"key"))).ToArray();
            if (selected.Length == 0) { Fail("请勾选至少一个新项目。"); return; }
            if (selected.Length + Allowed.Count() > MaxProjects) { Fail("一次最多保留 128 个授权项目。"); return; }
            if (selected.Any(x=>!UsableFolder(Str(x,"directory")) || !ValidScope(Str(x,"key")))) {
                Fail("只能关联本机普通目录，请检查路径和目录链接。"); return;
            }
            if (grant == null && !ConfirmReset()) return;
            bool adding = grant != null, paused = adding && grant.Paused;
            string note = "";
            try {
                if (!adding) {
                    OpenBook();
                    if (book.Current != null) throw new IOException();
                }
                var next = new ProjectBook { Current=book.Current, Pinned=book.Pinned,
                    Stamp=book.Stamp, Items=new List<ProjectState>(book.Items) };
                ProjectState old = null;
                try { old = PriorCounters(); }
                catch { note = "alpha.11 记录正被占用或无法验证。本版独立计数，旧记录未改动。"; }
                foreach (var row in selected) {
                    string key = Str(row,"key"), dir = Str(row,"directory");
                    var previous = next.Items.SingleOrDefault(p=>p.Key == key);
                    if (previous != null && previous.Directory != null) throw new IOException();
                    if (previous == null && old != null && old.Key == key && SameFolder(old.Directory,dir)) {
                        previous = old;
                        note = "已沿用所选项目的 alpha.11 本机累计，未改动旧版。";
                    }
                    var item = SetDirectory(previous,key,dir);
                    next.Items.RemoveAll(p=>p.Key == key);
                    next.Items.Add(item);
                    if (next.Current == null) next.Current = key;
                }
                WriteBook(next);
                book = next;
            } catch {
                if (!adding) { ReleaseGrant(); book = new ProjectBook(); }
                Fail("未新增授权。请检查保存权限或关闭使用该记录的其他窗口后重试。"); return;
            }
            grant = Allowed.Single(x=>x.Key == book.Current);
            StopLive();
            projectPicker = null;
            chosenProjects.Clear();
            projectNote = note;
            if (!adding) ResetProjectInputs();
            var hint = LaunchHint();
            launchProject = !HasThread && !book.Pinned && Allowed.Any(x=>SameFolder(x.Directory,hint)) ? hint : null;
            launchMismatch = false;
            if (paused) { ShowPage(4); return; }
            StartProject();
        }
        void ResetProjectInputs() {
            // The request ceiling applies to the whole window across switches.
            int sent = RequestsUsed;
            string cap = requestLimit;
            ClearWork();
            carriedRequests = sent;
            requestLimit = cap;
            examples.Clear(); imported.Clear(); scopes.Clear();
            observeOnly = fromExample = additionalFiles = false;
            burn = harness = schedule = reference = productivity = comparison = null;
            referenceKey = referenceAction = null;
            budget = null; budgetText = ""; workMode = "balanced";
            feedback = null;
            projectStats = null;
            currentTotals.Clear();
            ResetScenario();
            SetSession(null);
        }
        void StartProject() {
            if (grant == null || closed) return;
            StopLive();
            if (launchMismatch) { projectNote = ""; launchMismatch = false; launchProject = null; }
            recent = null;
            projectStats = null;
            currentTotals.Clear();
            projectBasis = "";
            SetSession(null);
            ResetScenario();
            if (grant.Paused) { grant.Paused = false; SaveProject(); }
            tracking = true;
            waiting = null;
            ShowPage(5);
            liveTimer.Start();
            LiveTick();
        }
        void PauseProject() {
            StopLive();
            if (grant != null) { grant.Paused = true; SaveProject(); }
        }
        void PickProject(ProjectState item, bool pin) {
            if (grant == null || !Allowed.Contains(item)) return;
            if (HasThread && item != grant) { Fail("启动线程已指定项目。可从统一版直接启动后手动固定其他项目。"); return; }
            if (grant != item && !ConfirmReset()) return;
            bool paused = grant.Paused;
            StopLive();
            if (grant != item) ResetProjectInputs();
            grant = item;
            grant.Paused = paused;
            book.Current = item.Key;
            book.Pinned = pin;
            book.Stamp = 0;
            launchProject = null;
            launchMismatch = false;
            projectNote = "";
            projectBasis = pin ? "manual" : "";
            SaveProject();
            if (paused) ShowPage(4);
            else { StartProject(); ShowPage(4); }
        }
        void RevokeProject(ProjectState remove) {
            if (grant == null || remove != null && !Allowed.Contains(remove)) return;
            bool changing = remove == null || remove == grant;
            if (changing && !ConfirmReset()) return;
            bool paused = grant.Paused || launchMismatch;
            var next = new ProjectBook { Pinned=!changing && book.Pinned, Stamp=changing ? 0 : book.Stamp };
            foreach (var item in book.Items)
                next.Items.Add(item.Directory != null && (remove == null || item == remove) ?
                    SetDirectory(item,item.Key,null) : item);
            var active = changing ? next.Items.FirstOrDefault(p=>p.Directory != null) : grant;
            if (active != null) { next.Current = active.Key; active.Paused = paused; }
            StopLive();
            try { WriteBook(next); }
            catch {
                grant.Paused = true;
                Fail("已停止本窗口读取，但撤销未能写入。请检查权限后重试，重启可能恢复原授权。"); return;
            }
            if (changing) ResetProjectInputs();
            book = next;
            grant = active;
            launchMismatch = false;
            projectStats = projectPicker = null;
            currentTotals.Clear();
            projectNote = projectBasis = "";
            waiting = launchProject = null;
            if (grant == null) { ReleaseGrant(); ShowPage(5); }
            else if (paused) ShowPage(4);
            else StartProject();
        }
        bool AcceptProject(Data value) {
            var choice = Map(value,"selection");
            if (choice == null) {
                projectStats = null;
                currentTotals.Clear();
                projectBasis = "";
                return false;
            }
            var next = Allowed.SingleOrDefault(p=>p.Key == Str(choice,"key"));
            if (next == null || (book.Pinned && !HasThread && next != grant)) throw new InvalidDataException();
            bool changed = grant != next;
            if (changed && HoldProject) {
                // Edits can start between requesting a poll and receiving it.
                // Do not render a single field from the other project.
                projectBasis = "deferred";
                UpdateProjectText();
                return true;
            }
            if (changed) {
                ResetProjectInputs();
                grant = next;
                grant.Paused = false;
                book.Current = next.Key;
                projectNote = "";
                repaint = true;
            }
            projectBasis = Str(choice,"basis");
            projectStats = Map(value,"project");
            launchProject = null;
            long stamp = Number(choice,"stamp") ?? 0;
            bool write = storeDirty || changed || (projectBasis != "deferred" && stamp != book.Stamp);
            if (projectBasis != "deferred") book.Stamp = stamp;
            var today = Today();
            var index = Allowed.ToDictionary(p=>p.Key);
            currentTotals.Clear();
            foreach (var row in Rows(value,"portfolio")) {
                ProjectState item;
                if (!index.TryGetValue(Str(row,"key"),out item)) throw new InvalidDataException();
                currentTotals.Add(item.Key,row);
                write |= RecordDay(item,row,today);
            }
            if (write) SaveProject();
            if (page == 4 && (write || Flag(value,"projectChanged"))) repaint = true;
            if (changed) waiting = null;
            return false;
        }
        void ProjectChoices() {
            var items = Rows(projectPicker,"items").ToArray();
            var current = new HashSet<string>(Allowed.Select(p=>p.Key));
            Add(Section(grant == null ? "选择自动分析的项目" : "添加项目",
                "可一次勾选多个完整目录。同名项目分别统计，未勾选的新目录不会自动加入。"));
            Add(Note("只在本机分析所选项目的 Codex 活动和归档会话、命令与输出。自动切换时同步核对当前项目的 Token Harness 指标和 .forkgauge/reports 下的指定报告。" +
                "\n用 Windows 当前用户加密保存授权、数值历史和本机累计。可沿用同一目录的 alpha.11 累计。不会保存会话正文、上传或启用模型。可随时暂停、固定或撤销。"));
            if (Flag(projectPicker,"missingThread")) Add(Note("启动线程暂未找到。可以授权目录，线程恢复前不会改读别的项目。",true));
            if (items.Length == 0) Add(Note("尚未识别项目。可从工作目录启动统一版，或等有本机记录后刷新。"));
            var summary = Type("",13,Green,true);
            var confirm = ButtonFor(grant == null ? "授权所选项目" : "加入所选项目",AuthorizeSelection);
            Action refresh = () => {
                summary.Text = "已选 " + N(chosenProjects.Count) + " 个新项目" +
                    (current.Count == 0 ? "" : "    ·    已授权 " + N(current.Count) + " 个");
                confirm.IsEnabled = chosenProjects.Count > 0;
            };
            refresh();
            Add(Ends(summary,Row(Secondary("刷新项目",FindProjects),Pad(Secondary("暂不关联",() => {
                projectPicker=null; chosenProjects.Clear(); ShowPage(grant == null ? 5 : 4);
            }),8),Pad(confirm,8))));
            var list = Stack();
            var entries = new List<KeyValuePair<string,FrameworkElement>>();
            if (items.Length > 6) {
                var filter = Entry("按目录筛选项目","");
                filter.TextChanged += (sender,args) => {
                    foreach (var pair in entries) pair.Value.Visibility =
                        pair.Key.IndexOf(filter.Text.Trim(),StringComparison.OrdinalIgnoreCase) >= 0 ?
                        Visibility.Visible : Visibility.Collapsed;
                };
                Add(Stack(Type("筛选目录，隐藏项仍保留勾选",12,Sub),Pad(filter,0,4)));
            }
            foreach (var row in items) {
                string key = Str(row,"key"), path = Str(row,"directory");
                bool existing = current.Contains(key);
                string hint = existing ? "已授权" : !Flag(row,"suggested") ? "本机项目" :
                    Flag(projectPicker,"pinned") ? "启动线程" : "启动目录";
                var check = new CheckBox { IsChecked=existing || chosenProjects.Contains(key), IsEnabled=!existing,
                    VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(2,0,12,0), Tag=key };
                System.Windows.Automation.AutomationProperties.SetName(check,path);
                check.Checked += (s,e)=> { chosenProjects.Add(key); refresh(); };
                check.Unchecked += (s,e)=> { chosenProjects.Remove(key); refresh(); };
                var label = Stack(Type(path,14,Ink,true),Pad(Type(hint + "    ·    " + N(Number(row,"files")) + " 份记录",12,Sub),0,3));
                label.MouseLeftButtonUp += (s,e)=> { if (check.IsEnabled) check.IsChecked = check.IsChecked != true; };
                var line = new DockPanel();
                DockPanel.SetDock(check,Dock.Left);
                line.Children.Add(check);
                line.Children.Add(label);
                var card = Pad(Box(line,White,12),0,0,0,7);
                entries.Add(new KeyValuePair<string,FrameworkElement>(path,card));
                list.Children.Add(card);
            }
            Add(list);
            if (items.Length > 6) Add(Secondary("回到上方确认授权",()=>scroll.ScrollToTop()));
        }

        string SelectionLabel() {
            if (!tracking) return launchMismatch ? "等待核对启动目录" : book.Pinned ? "已固定，暂停读取" : "暂停读取";
            switch (projectBasis) {
                case "thread": return "按指定线程定位";
                case "launch": return "按启动目录定位";
                case "input": return "跟随新的用户输入";
                case "recent-input": return "按最近一次用户输入定位";
                case "manual": return "手动固定";
                case "ambiguous": return "多项目同时有输入，保持当前选择";
                case "deferred": return "暂缓切换。请完成编辑、点“新任务”或在项目详情中手动切换";
                case "remembered": return Allowed.Count() > 1 ? "保留当前选择，等待新的用户输入" : "唯一授权项目";
                default: return "等待核对项目";
            }
        }
        readonly HashSet<string> expandedHistory = new HashSet<string>();
        static string HistoryLabel(ProjectDay day) {
            if (day == null) return "没有已核对的历史，等待完整会话";
            string text = day.Day + "    ·    ";
            if (day.Total.HasValue) text += N(day.Total) + " Token（双源 " + N(day.Verified) + " 次）";
            else text += "暂无双源合计";
            if (day.Single.HasValue) text += "    ·    单源 " + N(day.Single) + " Token";
            if (day.Blocked > 0) text += "    ·    待核对 " + N(day.Blocked) + " 次";
            return text;
        }
        void ProjectList(StackPanel panel) {
            int count = Allowed.Count();
            var actions = Row(Secondary("添加项目",FindProjects));
            if (book.Pinned) actions.Children.Add(Pad(Secondary("恢复自动切换",()=>PickProject(grant,false)),8));
            if (count > 1) actions.Children.Add(Pad(Secondary("全部撤销",()=>RevokeProject(null)),8));
            panel.Children.Add(Pad(Ends(Type("项目与历史    " + N(count),15,Ink,true),actions),0,14));
            panel.Children.Add(Pad(Type("每个日期保留一份可核对的累计快照，不能跨天相加。会话暂缺时仍保留历史。撤销后停止读取，重新授权同一目录可恢复数值。",12,Sub),0,6));
            foreach (var item in Allowed.OrderByDescending(x=>x == grant)) {
                var target = item;
                bool selected = item == grant;
                var last = item.History.OrderByDescending(x=>x.Day).FirstOrDefault();
                var heading = Type((selected ? "当前    " : "") + item.Directory,13,selected ? Green : Ink,true);
                Data live;
                bool stale = last != null && tracking && (!currentTotals.TryGetValue(item.Key,out live) ||
                    Number(live,"total") != last.Total || Number(live,"singleTotal") != last.Single);
                var line = Stack(heading,Pad(Type((stale ? "当前记录待核对，保留历史    " : "") + HistoryLabel(last),12,Sub),0,4),
                    Pad(Type("本机处理 " + N(item.LocalItems) + " 项    ·    " + N(item.Characters) + " 字符未外发" +
                        (item.BodyTokens > 0 ? "    ·    正文约 " + N(item.BodyTokens) + " Token" : "") +
                        "    ·    复用 " + N(item.Reuses) + " 次    ·    合并少发 " + N(item.Joined) + " 次",12,Sub),0,3));
                var controls = Row();
                if (count > 1 && !HasThread && (!selected || !book.Pinned))
                    controls.Children.Add(Secondary(selected ? "固定当前项目" : "切换并固定",()=>PickProject(target,true)));
                if (item.History.Count > 1) {
                    bool open = expandedHistory.Contains(item.Key);
                    controls.Children.Add(Pad(Secondary(open ? "收起历史" : "查看历史",()=>{
                        if (open) expandedHistory.Remove(target.Key);
                        else expandedHistory.Add(target.Key);
                        Draw();
                    }),controls.Children.Count > 0 ? 8 : 0));
                    if (open) foreach (var day in item.History.OrderByDescending(d=>d.Day).Skip(1))
                        line.Children.Add(Pad(Type(HistoryLabel(day) + "\n本机 " + N(day.LocalItems) + " 项，" +
                            N(day.Characters) + " 字符未外发，复用 " + N(day.Reuses) + " 次，合并少发 " + N(day.Joined) + " 次。",12,Sub),0,8));
                }
                if (count > 1) controls.Children.Add(Pad(Secondary("撤销此项目",()=>RevokeProject(target)),controls.Children.Count > 0 ? 8 : 0));
                if (controls.Children.Count > 0) line.Children.Add(Pad(controls,0,7));
                panel.Children.Add(Pad(Box(line,Wash,11,9,null),0,8));
            }
        }
        static string ProjectWait(string reason) {
            switch (reason) {
                case "project-mismatch": return "启动线程未授权、暂不可用或与固定选择冲突。请核对项目，必要时恢复自动切换。";
                case "project-unavailable": return "授权目录或本机数据源已变化。请核对授权，未跨项目读取。";
                case "project-unreadable": return "最近的会话过大、目录有变化或记录不完整。";
                case "project-wait": return "等待此项目的首份会话，未切换到其他项目。";
                case "unreadable": return "本机分析暂不可用，正在重试。";
                default: return "正在本机核对项目记录…";
            }
        }
        static string MeasureChange(long? value, string unit) {
            return value.HasValue ? (value < 0 ? "增加 " : "减少 ") + N(Math.Abs(value.Value)) + " " + unit : "—";
        }
        string ProjectBreakdown() {
            var p = projectStats;
            if (p == null) return tracking ? ProjectWait(waiting) : "已停止读取，历史快照保留。";
            var msg = "Codex    ·    活动 " + N(Number(p,"active")) + " 份，归档 " + N(Number(p,"archived")) +
                " 份。折叠副本 " + N(Number(p,"duplicates")) + " 份，待核对 " + N(Number(p,"blocked")) + " 次会话。" +
                "\n双源核对    ·    未缓存输入 " + N(Number(p,"fresh")) + "，缓存输入 " + N(Number(p,"cached")) +
                "，输出 " + N(Number(p,"output")) + "。缓存已含在总量中。";
            if (Number(p,"singles") > 0) msg += "\n另有 " + N(Number(p,"singles")) + " 次单源会话，合计 " +
                N(Number(p,"singleTotal")) + " Token，未与双源相加。";
            if (Number(p,"unreadable") > 0) msg += "\n有文件首行无法归属，已跳过。";
            if (Number(p,"findings") > 0) msg += "\n本项目有 " + N(Number(p,"findings")) + " 条复核线索。重复输出无法直接换算成节省金额。";
            var h = Map(p,"harness");
            msg += "\nToken Harness 近 7 天    ·    ";
            if (Str(h,"state") == "ready") {
                msg += N(Number(h,"operations")) + " 项，已折叠 " + N(Number(h,"duplicates")) + " 条，跳过 " +
                    N(Number(h,"skipped")) + " 条。";
                if (Flag(h,"incomplete")) msg += "部分记录无法读取。";
                foreach (var key in new[] { "exactChars","exactTokens","estimateChars","estimateTokens" }) {
                    if (!Number(h,key).HasValue) continue;
                    msg += "\n" + (key.StartsWith("exact") ? "本机实测" : "本机估算") + "输出" +
                        MeasureChange(Number(h,key),key.EndsWith("Tokens") ? "Token" : "字符") + "。";
                }
            } else msg += Str(h,"state") == "absent" ? "未发现指标。" : "无法核对归属或计数，不使用全项目汇总。";
            foreach (var report in Rows(p,"reports")) {
                string name = Str(report,"source");
                msg += "\n独立报告    ·    " + ToolName(name) + "    " + ToolStatus(name,report);
            }
            if (Number(p,"rejected") > 0) msg += "\n有 " + N(Number(p,"rejected")) + " 份报告未通过校验，已跳过。";
            return msg;
        }
        void UpdateProjectText() {
            if (grant == null || projectHeadline == null) return;
            var p = projectStats;
            string state = tracking ? (p == null ? "等待核对" : "自动分析中") : "已暂停";
            string total = Number(p,"total").HasValue ?
                N(Number(p,"total")) + " Token  ·  " + N(Number(p,"verified")) + " 次双源核对" : "暂无双源合计";
            if (Number(p,"singles") > 0) total += "  ·  另有单源 " + N(Number(p,"singleTotal")) + " Token";
            projectHeadline.Text = state + "    " + Path.GetFileName(grant.Directory) + "    " + total;
            projectHeadline.ToolTip = grant.Directory;
            projectStatus.Text = SelectionLabel() + "    ·    已授权 " + N(Allowed.Count()) + " 个项目" +
                (Allowed.Count() > 1 ? "\n" + grant.Directory : "") + (saveNote == "" ? "" : "\n" + saveNote);
            bool mismatch = launchMismatch || waiting == "project-mismatch" || waiting == "project-unavailable";
            projectSavings.Text = mismatch ? (launchMismatch ? projectNote : ProjectWait(waiting)) :
                "关联期间已验收的本机处理 " + N(grant.LocalItems) + " 项，" + N(grant.Characters) +
                " 字符未外发" + (grant.BodyTokens > 0 ? "（正文约 " + N(grant.BodyTokens) + " Token）" : "") +
                "。同题复用 " + N(grant.Reuses) + " 次，合并少发 " + N(grant.Joined) + " 次。" +
                (grant.Unmetered > 0 ? " 有 " + N(grant.Unmetered) + " 份正文未估算。" : "") +
                (tracking && (p == null || waiting != null) ? "\n" + ProjectWait(waiting) : "") +
                (projectNote.Length > 0 ? "\n" + projectNote : "");
            if (projectDetails != null) projectDetails.Text = ProjectBreakdown();
        }
        void ProjectPanel(bool detail) {
            if (compactInstall) return;
            if (grant == null) {
                Add(Box(Ends(Stack(Type("自动统计项目用量",15,Ink,true),
                    Type("查找时只读取本机 Codex 会话首行。一次勾选多个目录，按项目自动切换统计。" +
                    (projectNote.Length == 0 ? "" : "\n" + projectNote),12,Sub)),
                    Secondary("查找项目",FindProjects)),White,13));
                return;
            }
            projectHeadline = Type("",15,Ink,true);
            projectStatus = Type("",12,Green,true);
            projectSavings = Type("",12,Sub);
            var actions = detail ? Row(Secondary(tracking ? "暂停项目" : "恢复项目",() => {
                if (tracking) { PauseProject(); frozen = session != null; ShowPage(4); }
                else StartProject();
            }),Allowed.Count() == 1 ? Pad(Secondary("撤销授权",()=>RevokeProject(null)),8) : null) :
                Row(Secondary("项目详情",() => ShowPage(4)));
            var panel = Stack(Ends(projectHeadline,actions),Pad(projectStatus,0,3),Pad(projectSavings,0,4));
            if (detail) {
                ProjectList(panel);
                panel.Children.Add(Pad(Type("当前项目的计量明细",15,Ink,true),0,13));
                projectDetails = Type("",13,Sub);
                panel.Children.Add(Pad(projectDetails,0,6));
                panel.Children.Add(Pad(Type("本机处理只计关联期间通过验收的任务，内置示例不计。未外发的正文按 o200k_base 估算。不同来源分别列示，不相加，不从账单扣除。" +
                    "切换时清空临时参照、答复和连接许可。只切换窗口且没有新输入时，可在此手动固定。",12,Sub),0,8));
                panel.Children.Add(Pad(Secondary("返回开始工作",() => ShowPage(5)),0,9));
            }
            UpdateProjectText();
            Add(Box(panel,White,13));
        }

        ProjectState approvedProject;
        ProjectState ActiveProject { get { return tracking && projectStats != null ? grant : null; } }
        static bool BuiltInSample(string task) {
            return new[] { DedupTask, SampleTask, SampleTaskB, CombinedSample, MixedSample, ThinkingTask }.Contains(task);
        }
        async void CreditLocalWork(Work entry) {
            var owner = ActiveProject;
            if (owner == null || owner != entry.Project || entry.Credited || !entry.Accepted || entry.Incomplete ||
                entry.Reopened || BuiltInSample(entry.Task)) return;
            entry.Credited = true;
            bool joined = entry.ModelItems > 1 && !entry.Isolated && entry.Calls.Any(c => c.Dispatched);
            if (joined) owner.Joined += entry.ModelItems - 1;
            if (entry.LocalItems == 0) {
                if (joined) SaveCredit(owner);
                return;
            }
            owner.LocalItems += entry.LocalItems;
            owner.Characters += entry.KeptChars;
            owner.Unmetered++;
            SaveCredit(owner);
            string kept = entry.KeptBody ?? (entry.Local ? entry.Task : null);
            entry.KeptBody = null;
            if (String.IsNullOrEmpty(kept) || kept.Length > 48000) return;
            try {
                var data = await Task.Run(() => Engine(new[] { kept }, true));
                if (closed || grant == null || !Allowed.Contains(owner)) return;
                var measured = TokenValue(Rows(data,"counts").Single(),"tokens");
                if (measured.HasValue && measured.Value > 0) {
                    owner.BodyTokens += measured.Value;
                    owner.Unmetered--;
                    SaveCredit(owner);
                }
            } catch { /* Keep the measured characters. Never fill in a guessed ratio. */ }
        }
        void CreditReuse() {
            if (approvedProject == null || ActiveProject != approvedProject || BuiltInSample(directText)) return;
            approvedProject.Reuses++;
            SaveCredit(approvedProject);
        }
    }
}
