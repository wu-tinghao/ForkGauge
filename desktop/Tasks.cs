using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Data = System.Collections.Generic.Dictionary<string,object>;

namespace ForkGauge {
    partial class Desk {
        const string WindowTitle = "ForkGauge   /   0.2.0-alpha.12";
        Data recent;
        object draftRequest;
        string logInput = "", logResult = "", logSummary = "", notes = "", handoffResult = "", handoffContext = "";
        const int MaxLog = 2 * 1024 * 1024;

        // Keep the user's dates verbatim. Offer this shortcut only when
        // every clause is accounted for. Unstructured prose stays untouched.
        const string TaskDay = @"(?:(?:本|下|这)?(?:周|星期|礼拜)[一二三四五六日天]|今天|明天|后天|(?:\d{1,2}月)?\d{1,2}[号日]|\d{4}-\d{2}-\d{2})";
        static readonly Regex TaskRow = new Regex(
            @"^(?:(?<owner>[\p{L}·]{1,12}|@[\w.-]{1,30})[ \t:：]+|(?<owner>[小老][\u4e00-\u9fff]{1,2}?))?(?<day>" +
            TaskDay + @")\s*(?<action>\S.{0,99})$", RegexOptions.CultureInvariant);
        static string LocalList(string raw) {
            if (String.IsNullOrWhiteSpace(raw) || raw.Length > 4096 || Secret.IsMatch(raw)) return null;
            string text = raw.Trim().Replace("\r\n", "\n").Replace('\r', '\n');
            if (Mask(text) != text) return null;
            int boundary = text.IndexOfAny("。\n".ToCharArray());
            string lead = boundary > 0 ? text.Substring(0, boundary) : "";
            if (lead.Contains("整理") && lead.Contains("待办") && !Regex.IsMatch(lead, TaskDay))
                text = text.Substring(boundary + 1).Trim();
            var lines = new List<string>();
            bool unassigned = false;
            foreach (var clause in Regex.Split(text, @"[，,。；;\n]+")) {
                string part = clause.Trim();
                if (part == "") continue;
                var tag = Regex.Match(part, @"^([甲乙丙丁]|第[一二三四五六七八九\d]+组)[：:]\s*");
                if (tag.Success) {
                    lines.Add(tag.Groups[1].Value);
                    part = part.Substring(tag.Length);
                    unassigned = false;
                }
                if (unassigned && Regex.IsMatch(part, @"^(?:负责人|检查人|核对人|执行人|经办人|人员)待定$")) {
                    unassigned = false;
                    continue;
                }
                var match = TaskRow.Match(part);
                if (!match.Success || Regex.IsMatch(match.Groups["action"].Value, TaskDay) ||
                    Regex.IsMatch(part, @"[？?]|待确认|可能|取消|是否|不要|改为|不是|如果|暂缓|延期|不再|不需|不用|原定")) return null;
                string owner = match.Groups["owner"].Value;
                unassigned = owner.Length == 0;
                lines.Add((unassigned ? "待定" : owner) + "　" + match.Groups["day"].Value + match.Groups["action"].Value);
            }
            if (lines.Count == 0 || lines.Count > 40) return null;
            return String.Join("\n", lines);
        }

        void ClearWork() {
            recent = null;
            logInput = logResult = logSummary = notes = handoffResult = handoffContext = "";
            ResetAgents();
            ClearDirect();
        }

        void Navigate(int target) {
            if (target != page) recent = null;
            if (target == 1 && session == null && !tracking) { FindRecent(false); return; }
            ShowPage(target);
        }

        FrameworkElement Job(string title, string description, string action, Action start, string icon) {
            return Box(Stack(Row(Symbol(icon, Green, 18), Pad(Type(title, 17, Ink, true), 9)),
                Pad(Type(description, 13, Sub), 0, 7, 0, 13), ButtonFor(action, start)));
        }
        void StartPage() {
            if (DirectPage()) return;
            if (compactInstall) {
                Add(Note("单文件模式。可在本机整理文字、精简日志、准备交接或使用已有连接。需要分析对话、估算正文或使用内置网关时，请从完整目录启动。"));
                Add(Columns(Job("把长日志变短", "粘贴报错或拖入日志，保留错误线索。", "粘贴或打开日志", () => ShowPage(6), Icons[6]),
                    Job("换对话接着做", "粘贴进度，生成交接稿。", "生成交接稿", () => Navigate(7), Icons[7])));
                return;
            }
            Add(Type("其他工作", 17, Ink, true));
            Add(Columns(
                Job("找出重复消耗", "按时间选一次 Codex 对话，查看重复操作和下一步怎么改。", "查看最近对话", () => FindRecent(false), Icons[1]),
                Job("把长日志变短", "粘贴报错或拖入日志，保留关键错误，合并重复行。", "粘贴或打开日志", () => ShowPage(6), Icons[6])));
            Add(Columns(
                Job("换对话接着做", "从对话提取任务和最后回复，或粘贴进度，生成交接稿。", "生成交接稿", () => Navigate(7), Icons[7]),
                Job("让两名智能体分工", "给出一项文字任务。第一位起草，第二位检查并修订。", "填写任务", () => ShowPage(8), Icons[8])));
            if (session != null) Add(Box(Ends(Type(HasSession ? "已保留上次检查的对话。" : "上次查看了合成示例。", 14, Ink),
                Secondary("返回检查结果", () => { recent = null; ShowPage(1); }))));
            if (!HasSession && !tracking && !SnapshotsOnly && grant == null)
                Add(Ends(Type("还没有 Codex 记录？先用合成对话体验。", 13, Sub), Secondary("试用示例", OpenSample)));
            Add(Ends(Type(grant == null && !tracking ? "按项目自动分析用量，重启后继续。" : "想边做边看用量？可随时暂停。", 13, Sub),
                Secondary(tracking ? "查看跟踪" : grant == null ? "关联项目" : "恢复项目",
                    () => { if (tracking) ShowPage(0); else if (grant == null) FindProjects(); else StartProject(); })));
        }
        void OpenSample() {
            recent = null;
            ResetScenario();
            SetSession(sample);
            ShowPage(0);
        }
        void FindRecent(bool draft) {
            Request(new { action = "recent", project = ProjectBinding }, "未能列出本机对话。请检查本机记录及项目范围。",
                result => { recent = result; ShowPage(draft ? 7 : 1); });
        }
        void RecentPicker(bool draft) {
            var pinned = Flag(recent, "pinned");
            Add(Section(draft ? "选一份对话生成交接稿" : "你想检查哪次对话？",
                (Flag(recent,"project") ? "仅列出本项目最近 8 份记录。" : pinned ? "只列出启动时指定的线程。" : "按最后更新时间排列，最多显示 8 份。") +
                (draft ? "选中后仅读取该文件，提取最近一轮要求和最后回复，替换当前草稿。" :
                "选中后才在本机分析这一份对话的用量、命令和输出。不会自动切换项目。")));
            var items = recent == null ? new Data[0] : Rows(recent, "items").ToArray();
            if (items.Length == 0) Add(Note(pinned ? "指定的线程还没有可读的记录。可以稍后刷新，或自己选文件。" :
                "暂时没有找到 Codex 对话。可在 Codex 完成一次对话后刷新，或直接选择一个 JSONL 文件。"));
            for (int index = 0; index < items.Length; index++) {
                var item = items[index];
                string key = Str(item, "key");
                var changed = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(Number(item, "modified").Value).ToLocalTime();
                var title = (pinned ? "指定线程" : index == 0 ? "最近更新" : "最后更新") + "    " + changed.ToString("MM-dd HH:mm:ss");
                var detail = "创建于 " + Str(item, "label") + "    ·    " + N(Number(item, "size") / 1024.0) + " KiB";
                Add(Box(Ends(Stack(Type(title, 15, Ink, true), Type(detail, 13, Sub)),
                    ButtonFor(draft ? "提取这一份" : "检查这一份", () =>
                        Request(new { action = "inspect-recent", key, handoff = draft, project = ProjectBinding },
                            "所选记录已变化或无法读取。请刷新后重新选择。",
                            result => LoadedSession(result, draft, new { action = "inspect-recent", key, handoff = true, project = ProjectBinding }))))));
            }
            Add(Row(Secondary("刷新列表", () => FindRecent(draft)), Pad(Secondary("自己选文件", () => Choose(true)), 10),
                draft ? Pad(Secondary("返回草稿", () => { recent = null; ShowPage(7); }), 10) : null));
        }
        void ExtractChecked() {
            var identity = sessionKey;
            Request(draftRequest, "原对话已不可用。请重新选择。", result => {
                if (Str(result, "matchKey") != identity) { Fail("记录身份已变化，请重新选择对话。"); return; }
                LoadedSession(result, true);
            });
        }
        void LoadedSession(Data result, bool draft, object repeat = null) {
            recent = null;
            if (draft) {
                var extracted = Map(result, "draft");
                string task = Str(extracted, "request"), reply = Str(extracted, "reply");
                if (task == "" && reply == "") {
                    Fail("没有找到可提取的用户要求或已结束的回复。请粘贴任务与进度，原草稿仍保留。");
                    return;
                }
                if ((notes != "" || handoffResult != "") && MessageBox.Show(this, "要用所选对话替换当前交接草稿吗？",
                    "替换交接稿", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) {
                    ShowPage(7);
                    return;
                }
                notes = Mask("最近的要求\n" + (task == "" ? "待补充" : task) +
                    "\n\n上次回复（待核实）\n" + (reply == "" ? "尚无完整回复" : reply));
                handoffContext = ContextNote(result);
                handoffResult = MakeHandoff(notes, handoffContext);
                ShowPage(7);
                return;
            }
            PauseProject();
            ResetScenario();
            SetSession(result);
            if (sessionKey != null) draftRequest = repeat;
            ShowPage(reference == null ? 1 : 2);
        }
        static string ContextNote(Data data) {
            var decision = Map(Map(data, "strategies"), "balanced");
            var context = Map(data, "contextAdvice");
            return "会话建议   " + Advice[Str(decision, "decision")] +
                (context == null ? "" : "   ·   最近输入约占窗口 " + N(Convert.ToDouble(context["ratio"]) * 100) + "%") +
                "\n" + Str(decision, "reason") + (Str(decision, "breakEven") == "" ? "" : "\n" + Str(decision, "breakEven"));
        }
        static TextBox Editor(string label, string text, int height, int limit, Action<string> changed = null) {
            var input = Entry(label, text);
            input.AcceptsReturn = true;
            input.TextWrapping = TextWrapping.Wrap;
            input.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            input.MaxLength = limit;
            input.Height = height;
            input.FontSize = 14;
            input.VerticalContentAlignment = VerticalAlignment.Top;
            input.IsReadOnly = changed == null;
            if (changed != null) input.TextChanged += (sender, args) => changed(input.Text);
            return input;
        }
        FrameworkElement CopyButton(string title, Func<string> content) {
            Button copy = null;
            copy = ButtonFor(title, () => {
                var text = content();
                if (String.IsNullOrWhiteSpace(text)) { Fail("内容为空，请先补充内容。"); return; }
                CopyText(text);
                if (feedback == null) copy.Content = Type("已复制，可粘贴", 13, White, true);
            });
            return copy;
        }

        static readonly Regex Secret = new Regex(@"(?i)(?:\bauthorization\b|\bbearer\s+\S+|\b(?:x[-_])?(?:api[-_]?key|access[-_]?token|refresh[-_]?token|password|passwd|secret|cookie|token)\b[""']?\s*[=:]|\b(?:sk-|ghp_|github_pat_)[a-z0-9_-]{12,}|(?:密码|密钥)\s*[:：=])");
        static string Mask(string text) {
            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            bool key = false;
            for (int index = 0; index < lines.Length; index++) {
                var line = lines[index];
                if (line.Contains("-----BEGIN") && line.Contains("PRIVATE KEY")) key = true;
                if (key || Secret.IsMatch(line)) lines[index] = "〔疑似敏感行已隐藏〕";
                if (line.Contains("-----END") && line.Contains("PRIVATE KEY")) key = false;
            }
            return String.Join("\n", lines);
        }
        static readonly Regex PassingTest = new Regex(@"(?i)^\s*(?:[✓✔]|ok\s+\d+\s+-|\[pass\]|\[ *ok *\])");
        static readonly Regex TestSummary = new Regex(@"(?i)^\s*(?:ℹ|#)\s*(tests|suites|pass|fail|cancelled|skipped|todo|duration_ms)\s+\d+");
        static readonly Regex Important = new Regex(@"(?i)error|fail|fatal|panic|exception|traceback|assert|denied|timeout|warn|caused by|not found|cannot|exit code [1-9]|^\s*(?:[✖✗×]|not ok\s+\d+)|失败|异常|错误|拒绝|无法|超时|警告");
        static string Condense(string raw, out string summary) {
            string clean = Mask(raw);
            var lines = clean.Split('\n');
            var positions = new Dictionary<string,int>(StringComparer.Ordinal);
            var counts = new Dictionary<int,int>();
            var priority = new List<int>();
            var ordinary = new List<int>();
            var summaries = new List<int>();
            int repeats = 0;
            for (int index = 0; index < lines.Length; index++) {
                string line = lines[index];
                if (String.IsNullOrWhiteSpace(line)) continue;
                int firstLine;
                if (positions.TryGetValue(line, out firstLine)) { counts[firstLine]++; repeats++; continue; }
                positions[line] = index;
                counts[index] = 1;
                if (TestSummary.IsMatch(line)) summaries.Add(index);
                else if (!PassingTest.IsMatch(line) && Important.IsMatch(line)) priority.Add(index);
                else ordinary.Add(index);
            }
            var chosen = new SortedSet<int>(priority.Take(24).Concat(priority.Skip(Math.Max(0, priority.Count - 8))));
            foreach (int index in chosen.ToArray()) {
                if (index > 0 && positions.ContainsKey(lines[index - 1])) chosen.Add(positions[lines[index - 1]]);
                if (index + 1 < lines.Length && positions.ContainsKey(lines[index + 1])) chosen.Add(positions[lines[index + 1]]);
            }
            chosen.UnionWith(ordinary.Take(3));
            chosen.UnionWith(ordinary.Skip(Math.Max(0, ordinary.Count - 7)));
            chosen.UnionWith(summaries.Skip(Math.Max(0, summaries.Count - 16)));
            var result = new List<string>();
            int clipped = 0;
            foreach (int index in chosen) {
                string value = lines[index];
                if (value.Length > 480) {
                    clipped++;
                    value = value.Substring(0, 310) + " …〔此行已截短〕… " + value.Substring(value.Length - 140);
                }
                result.Add("L" + (index + 1) + (counts[index] > 1 ? " ×" + counts[index] : "") + "  " + value);
            }
            int omitted = positions.Count - chosen.Count;
            int missingAlerts = priority.Count(index => !chosen.Contains(index));
            string warning = (omitted > 0 ? "已省略 " + N(omitted) + " 种不同的行。" : "") +
                (missingAlerts > 0 ? "其中 " + N(missingAlerts) + " 种含报错或警告，请查看原文。" : "") +
                (clipped > 0 ? "截短 " + N(clipped) + " 行。" : "");
            string condensed = String.Join("\n", result) + (warning == "" ? "" : "\n" + warning);
            bool shorter = condensed.Length < clean.Length;
            string output = shorter ? condensed : clean;
            summary = N(raw.Length) + " → " + N(output.Length) + " 字符    ·    " + N(priority.Count) + " 种错误或警告线索    ·    " +
                (shorter ? (repeats > 0 ? "合并 " + N(repeats) + " 次重复。" : "") + warning : "保留原有行序，精简会让内容更长。");
            return output;
        }
        void OpenLog(string path) {
            try {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                    if (!LocalFile(path) || stream.Length > MaxLog || stream.Length == 0) throw new InvalidDataException();
                    using (var reader = new StreamReader(stream, new UTF8Encoding(false, true))) {
                        string text = reader.ReadToEnd();
                        if (text.Contains("\0") || String.IsNullOrWhiteSpace(text)) throw new InvalidDataException();
                        logInput = text;
                    }
                }
                ShortenLog();
            } catch (Exception) { Fail("请选择 2 MiB 以内的本机 UTF-8 文本日志，或直接粘贴一段报错。"); }
        }
        void ShortenLog() {
            if (String.IsNullOrWhiteSpace(logInput) || logInput.Length > MaxLog) { Fail("请粘贴日志，每次最多 2,097,152 个字符。"); return; }
            logResult = Condense(logInput, out logSummary);
            ShowPage(6);
        }
        void LogPage() {
            var result = Stack();
            var input = Editor("原始日志", logInput, logResult == "" ? 205 : 100, 0, text => {
                logInput = text;
                logResult = logSummary = "";
                result.Children.Clear();
            });
            Add(Box(Stack(Section("粘贴日志，或拖入 .log / .txt 文件", "优先保留报错、相邻行和末尾输出。只在本机处理，原文件不变。"),
                input, Pad(Row(ButtonFor("精简日志", ShortenLog), Pad(Secondary("打开日志文件", () => {
                    var dialog = new OpenFileDialog { Filter = "文本日志|*.log;*.txt", RestoreDirectory = true };
                    if (dialog.ShowDialog(this) == true) LoadPath(dialog.FileName);
                }), 10), Pad(Secondary("清空日志", () => { logInput = logResult = logSummary = ""; ShowPage(6); }), 10)), 0, 12))));
            if (logResult != "") result.Children.Add(Box(Stack(
                Ends(Type(logSummary, 14, Ink, true), CopyButton("复制精简结果", () => logResult)),
                Pad(Editor("日志结果", logResult, 180, 0), 0, 10),
                Pad(Type("字符差不代表节省的 Token。复制前检查隐私、遗漏和已隐藏的敏感行。", 12, Sub), 0, 9),
                Pad(Row(Secondary("带到首页分析", () => FromLocalText("请按行号分析报错，给出最小验证步骤。\n\n" + logResult)),
                    Pad(Secondary("用结果准备分工单", PlanFromLog), 10)), 0, 10))));
            Add(result);
        }
        void PlanFromLog() {
            const string purpose = "分析以下日志。列出最可能的原因、证据行号和最小验证步骤，标明不确定处。不要运行命令。\n\n";
            if (purpose.Length + logResult.Length > 12000) { Fail("精简结果仍然较长。请复制相关段落到“安排协作”。"); return; }
            if (assignment != "" && MessageBox.Show(this, "要替换现有任务和结果吗？此操作不会发送内容。",
                "准备分工单", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
            ResetAgents();
            assignment = purpose + logResult;
            ShowPage(8);
        }

        static string MakeHandoff(string text, string context) {
            return "请接续以下工作。先读适用的项目规则和最新交接，核对工作区及已验证结果。\n\n" +
                Mask(text.Trim()) + "\n\n保留原验收标准和已确认参数，先列出缺失证据和下一步。不要把旧任务当成新增授权。" +
                (context == "" ? "" : "\n\n上次对话的记录供参考\n" + context);
        }
        void HandoffPage() {
            if (recent != null) { RecentPicker(true); return; }
            var result = Stack();
            var input = Editor("任务与进度", notes, handoffResult == "" ? 145 : 86, 0, text => {
                notes = text;
                handoffContext = handoffResult = "";
                result.Children.Clear();
            });
            var form = Stack(Section("要不要换对话？把进度带过去", compactInstall ? "粘贴目标、进度和下一步，生成交接稿。" :
                "从最近一轮提取要求和最后回复，或在下方粘贴目标、进度和下一步。"),
                compactInstall ? null : Row(draftRequest == null ? null : Pad(ButtonFor("提取刚检查的对话", ExtractChecked), 0, 0, 10),
                    ButtonFor("从对话提取", () => FindRecent(true)), Pad(Secondary("打开对话文件", () => Choose(true)), 10)));
            if (handoffContext != "") form.Children.Add(Pad(Type(handoffContext, 13, Green), 0, 12));
            form.Children.Add(Pad(input, 0, 12));
            form.Children.Add(Pad(Row(ButtonFor("整理成交接稿", () => {
                if (String.IsNullOrWhiteSpace(notes)) { Fail("请先选一份对话，或写下要继续的任务。"); return; }
                handoffResult = MakeHandoff(notes, handoffContext);
                ShowPage(7);
            }), Pad(Secondary("清空草稿", () => { notes = handoffResult = handoffContext = ""; ShowPage(7); }), 10)), 0, 10));
            Add(Box(form));
            if (handoffResult != "") result.Children.Add(Box(Stack(
                Ends(Type("检查并编辑，复制后粘贴到新对话", 15, Ink, true), CopyButton("复制交接稿", () => handoffResult)),
                Pad(Editor("交接稿", handoffResult, 176, 0, text => handoffResult = text), 0, 10),
                Pad(Ends(Type("请补齐遗漏的决定和验收结果，确认不含敏感内容。程序不会自动发送。", 12, Sub),
                    Secondary("带到首页接续", () => FromLocalText(handoffResult))), 0, 8))));
            Add(result);
        }
    }
}
