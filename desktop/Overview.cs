using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Data = System.Collections.Generic.Dictionary<string,object>;

namespace ForkGauge {
    partial class Desk {
        static readonly Dictionary<string,string> Status = new Dictionary<string,string> {
            {"verified", "双源一致"}, {"single_source", "仅一个来源"}, {"incomplete", "记录不完整"},
            {"discontinuous", "计量中断"}, {"unknown", "缺少用量"}, {"conflict", "来源冲突"}, {"inherited", "分叉继承"}
        };
        static readonly Dictionary<string,string> Advice = new Dictionary<string,string> {
            {"continue", "继续当前会话"}, {"compact", "考虑压缩后继续"}, {"handoff", "考虑新会话交接"},
            {"parallel", "考虑并行"}, {"local", "考虑本地脚本"}, {"insufficient", "证据不足"}
        };
        string StatusText { get { return Status.ContainsKey(Str(session, "status")) ? Status[Str(session, "status")] : "等待记录"; } }
        int ModeIndex { get { return workMode == "save" ? 0 : workMode == "fast" ? 2 : 1; } }
        bool HasSession { get { return session != null && !Flag(session, "demo"); } }
        bool SnapshotsOnly { get { return !HasSession && (scopes.Count > 0 || (comparison != null && !Flag(comparison, "synthetic")) || (schedule != null && !fromExample)); } }
        long? Observed { get { return Number(session, "total") ?? Number(session, "provisional"); } }
        bool Exceeded { get { return HasSession && budget.HasValue && Observed >= budget; } }
        bool Increased { get { return Number(harness, "inflated") > 0; } }
        Data StrategyNow { get { return Map(Map(session, "strategies"), workMode); } }
        static string BurnCost(Data report) {
            if (Number(report, "unpriced") > 0) return "有模型缺价";
            if (Str(report, "estimated") == "") return "暂无费用估算";
            var amount = Convert.ToDouble(report["estimated"]);
            return Str(report, "currency") + " " +
                (amount > 0 && amount < .01 ? "< 0.01" : amount.ToString("N2")) + " 估算";
        }
        static string ToolName(string key) {
            if (key == "codeburn") return "CodeBurn";
            if (key == "token-harness") return "Token Harness";
            if (key == "agent-office") return "Agent Office";
            return key == "ccam" ? "CCAM" : "ccusage";
        }
        string ToolStatus(string key, Data report) {
            if (Flag(report, "missing")) return "未找到记录目录";
            if (key == "codeburn" || key == "agent-office") return N(report["calls"]) + " 次调用  ·  " + BurnCost(report);
            if (key == "ccusage") return N(report["days"]) + " 天  ·  " + N(report["tokens"]) + " Token";
            if (key == "ccam") return N(report["sessions"]) + " 次会话  ·  " + N(report["subagents"]) + " 个子智能体";
            if (Number(report, "inflated") > 0) return N(report["inflated"]) + " 次输出变长";
            return Number(report, "totalRows") > 0 ? "已记录 " + N(report["totalRows"]) + " 组输出变化" : "暂无可核对的输出变化";
        }
        string VerifyHint() {
            var divergence = Map(session, "divergence");
            var marker = Number(divergence, "nearby_marker");
            if (Flag(session, "pending")) return "末行还在写入，等待补全后再判断。";
            if (Str(session, "status") == "conflict") return marker.HasValue
                ? "两路记录在压缩标记附近出现差异。仅显示各自读数，无法确认原因。"
                : "两路记录有差异，已暂停会话总量和预算判断。";
            if (Number(session, "provisional").HasValue) return "本轮还在进行，观察值可触发提醒。结束后再登记产出。";
            if (Str(session, "status") == "inherited") return "存在分叉继承，无法分清本次和上游的消耗。";
            return StatusText + "。可查看已有线索，暂不据此比较成本。";
        }
        FrameworkElement Hero() {
            var top = SnapshotsOnly ? null : Rows(session, "findings").FirstOrDefault();
            string title, detail, label = "查看体检", eyebrow = HasSession ? "当前建议" : "示例建议";
            int next = 1;
            if (Exceeded) {
                title = "已达到会话提醒值 " + N(budget);
                detail = "当前已记录 " + N(Observed) + " Token。先核对完成情况，本地提醒不会中断任务。";
            } else if (SnapshotsOnly) {
                eyebrow = "独立报告";
                if (!observeOnly && (Increased || Number(harness, "errors") > 0)) {
                    title = Increased ? "部分过滤让输出变长了" : "过滤记录里有处理错误";
                    detail = "查看异常次数和单位，再决定是否保留过滤。不能直接折算成订阅扣款。";
                    next = 4;
                    label = "查看工具记录";
                } else {
                    title = "报告已载入，单次会话尚未选择";
                    detail = "关联项目后自动核对用量。不同工具统计的范围可能重叠，报告单独展示。";
                    next = scopes.Count > 0 ? 4 : (schedule != null ? 3 : 2);
                    label = "查看报告";
                }
            } else if (observeOnly) {
                eyebrow = "仅观察";
                title = "本次已检查 " + N(session["lines"]) + " 行记录";
                detail = Observed.HasValue ? "显示用量和可核查的线索，已隐藏首页策略建议。" : VerifyHint();
            } else if (top != null) {
                var rule = Str(top, "rule");
                title = rule == "same-failure" ? "先检查失败原因，再重试" :
                    (rule == "same-read" ? "同一份资料被重复读取" : "先让 AI 只看关键几行");
                detail = Str(top, "title") + Str(top, "action");
            } else if (!Observed.HasValue) {
                title = "暂时无法确认会话总量";
                detail = VerifyHint();
            } else {
                title = Advice[Str(StrategyNow, "decision")];
                detail = Str(StrategyNow, "reason");
                if (Number(session, "provisional").HasValue) { title = "本轮正在进行"; detail = VerifyHint(); }
                next = 3;
                label = "查看策略依据";
            }
            var inner = Stack(Row(Symbol("\uE945", Mint), Pad(Type(eyebrow, 13, Mint, true), 8)),
                Pad(Type(title, 22, White, true), 0, 9), Pad(Type(detail, 13, "#D3E8E5"), 0, 5, 0, 16),
                ButtonFor(label, () => ShowPage(next), Mint, Navy, "\uE8A7"));
            inner.MaxWidth = 510;
            inner.HorizontalAlignment = HorizontalAlignment.Left;
            var canvas = new Grid();
            canvas.Children.Add(new Weave { IsHitTestVisible = false });
            canvas.Children.Add(Pad(inner, 24, 18, 140, 20));
            var frame = Box(canvas, Navy, 0, 16, null);
            frame.Background = new LinearGradientBrush(Paint("#103E43").Color, Paint("#146458").Color, 18);
            return frame;
        }

        void Home() {
            if (!HasSession && !SnapshotsOnly)
                Add(Note("正在体验合成示例。点右上角“关联项目”可自动核对 Codex 用量，无需填写耗时或 Token。"));
            Add(Hero());
            if (!SnapshotsOnly) {
                var tasks = Map(session, "tasks");
                var perTurn = Number(Map(session, "efficiency"), "tokensPerTask");
                var observed = Number(session, "provisional").HasValue;
                Add(Columns(
                    Metric(observed ? "进行中观察值" : "本次会话用量", N(Observed), (observed ? "双源暂时一致" : StatusText) + "  ·  Token", "\uE7C1"),
                    Metric("已结束轮次", N(Number(tasks, "completed")), "进行中 " + N(Number(tasks, "open")) +
                        "  ·  中断 " + N(Number(tasks, "aborted")), "\uE9D9"),
                    productivity == null ? Metric("平均每轮", N(perTurn), "Token  ·  未核验成果质量", "\uE9F9") :
                    Metric("每项合格产出", N(productivity["perTask"]), "Token  ·  通过 " + N(productivity["accepted"]) + " 项", "\uE9F9")));
                if (!Observed.HasValue) Add(EvidenceGap());
                var check = Map(session, "contextAdvice");
                var ratio = check == null ? "" : "  ·  约占窗口 " + (Convert.ToDouble(check["ratio"]) * 100).ToString("0.#") + "%";
                var summary = "输入 " + N(session["first"]) + " → " + N(session["last"]) + " Token" + ratio;
                Add(Box(Ends(Stack(Type(summary, 15, Ink, true),
                    Pad(Type(N(session["found"]) + " 条线索  ·  " + N(session["paired"]) + " / " + N(session["calls"]) +
                    " 次工具调用有配对输出", 13, Sub), 0, 5)), Secondary("核对产出", () => ShowPage(2)))));
                Add(ModeCard());
            }
            if (scopes.Count > 0) {
                var records = Stack(Ends(Type("独立报告  ·  按来源隔离", 16, Ink, true), Secondary("查看明细", () => ShowPage(4))));
                if (!observeOnly) records.Children.Add(Pad(Type(ToolPriority(), 13, Green), 0, 10));
                foreach (var key in scopes.Keys.OrderBy(item => item)) {
                    var report = key == "codeburn" ? burn : key == "token-harness" ? harness : imported[key];
                    records.Children.Add(Pad(Ends(Type(ToolName(key), 14, Ink, true), Type(ToolStatus(key, report), 13, Sub)), 0, 12));
                }
                Add(Box(records));
            }
        }
        FrameworkElement EvidenceGap() {
            var sources = Map(session, "sources");
            var round = Map(session, "round");
            var divergence = Map(session, "divergence");
            var lines = Stack(Type(VerifyHint(), 14, Warn, true));
            if (Number(sources, "records").HasValue || Number(sources, "counts").HasValue)
                lines.Children.Add(Pad(Type("请求记录 " + N(Number(sources, "records")) + "  ·  计数事件 " +
                    N(Number(sources, "counts")) + " Token（仅观察，不相加）", 13, Sub), 0, 6));
            if (divergence != null) lines.Children.Add(Pad(Type("首次可定位差异在记录行 " +
                Str(divergence, "line") + (Number(divergence, "nearby_marker").HasValue ?
                "  ·  附近压缩标记行 " + Str(divergence, "nearby_marker") : ""), 12, Sub), 0, 5));
            if (round != null) lines.Children.Add(Pad(Type("最近一轮已有 " + N(round["requests"]) +
                " 次请求的增量一致，共 " + N(round["tokens"]) + " Token。仅限这一轮。", 13, Green, true), 0, 7));
            return Box(lines);
        }
        FrameworkElement Preference() {
            return Segments(new[] { "节省优先", "智能平衡", "效率优先" }, ModeIndex,
                index => { workMode = new[] { "save", "balanced", "fast" }[index]; advice = null; observeOnly = false; Draw(); });
        }
        FrameworkElement ModeCard() {
            var content = Stack(Ends(Type("工作模式", 16, Ink, true),
                Secondary(observeOnly ? "显示建议" : "仅观察", () => { observeOnly = !observeOnly; Draw(); })));
            if (!observeOnly) {
                content.Children.Add(Pad(Preference(), 0, 9));
                content.Children.Add(Pad(Ends(Type("上下文  ·  " + Advice[Str(StrategyNow, "decision")], 14, Green, true),
                    Secondary("协作与回本条件", () => ShowPage(3))), 0, 12));
            }
            return Box(content);
        }

        FrameworkElement SessionPicker() {
            return grant == null ? Box(Ends(Section("自动分析项目用量", "关联一次即可持续核对。单份会话和报告可从“补充导入”打开。"),
                ButtonFor("查找项目", FindProjects))) :
                Box(Ends(Section("项目分析已暂停", "恢复后将继续核对此项目的活动与归档记录。"),ButtonFor("恢复项目", StartProject)));
        }

        FrameworkElement Mix() {
            var layout = Stack(Ends(Type(Number(session, "provisional").HasValue ? "进行中观察值" : "Token 构成", 16, Ink, true), Tag(StatusText)),
                Pad(Type(N(Observed), 28, Ink, true), 0, 6));
            var pieces = new[] { "fresh", "cached", "output" };
            string[] colors = { "#167A66", "#8FCBBF", "#626CA6" };
            string[] text = { "未缓存输入", "已缓存输入", "输出" };
            if (Number(session, "total") > 0 && pieces.All(key => session[key] != null)) {
                var strip = new Grid { Height = 8 };
                var metrics = new Grid();
                for (int index = 0; index < pieces.Length; index++) {
                    var value = session[pieces[index]];
                    strip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Convert.ToDouble(value), GridUnitType.Star) });
                    var mark = Box(null, colors[index], 0, 2, null);
                    Grid.SetColumn(mark, index);
                    strip.Children.Add(mark);
                    metrics.ColumnDefinitions.Add(new ColumnDefinition());
                    var cell = new Border { Padding = new Thickness(index == 0 ? 0 : 10, 4, 6, 4),
                        BorderBrush = Paint(Line), BorderThickness = new Thickness(index == 0 ? 0 : 1,0,0,0),
                        Child = Stack(Row(Box(null, colors[index], 4, 3, null), Pad(Type(text[index], 12, Sub), 7)),
                            Pad(Type(N(value), 20, Ink, true), 0, 3)) };
                    Grid.SetColumn(cell, index);
                    metrics.Children.Add(cell);
                }
                layout.Children.Add(metrics);
                layout.Children.Add(Pad(strip, 0, 10, 0, 0));
            } else if (Number(session, "provisional").HasValue) layout.Children.Add(Type(VerifyHint(), 13, Sub));
            else layout.Children.Add(Type("输入 " + N(session["input"]) + "    输出 " + N(session["output"]) +
                "    未知项以横线显示。", 13, Sub));
            layout.Children.Add(Pad(Type("只统计已记录的请求。缓存输入已包含在总量中，不能折算为订阅扣款。", 12, Sub), 0, 13));
            return Box(layout);
        }
        void Diagnosis() {
            if (SnapshotsOnly) { Add(SessionPicker()); return; }
            if (!observeOnly) {
                Add(NextAction());
                if (!tracking) WorkflowDraft();
            }
            if (!Observed.HasValue) Add(EvidenceGap());
            Add(Mix());
            Add(Columns(Metric("首次输入", N(session["first"]), "Token", "\uE8B5"),
                Metric("末次输入", N(session["last"]), "Token", "\uE8B6"),
                Metric("输入峰值", N(session["peak"]), N(session["points"]) + " 个已知输入点", "\uE9D2")));
            Add(Section("消耗线索   " + N(session["found"]), "本次检查 " + N(session["lines"]) + " 行记录，" +
                N(session["calls"]) + " 次工具调用中 " + N(session["paired"]) + " 次有可解析的命令结果。最多列出前 20 项。"));
            if (Number(session, "found") == 0) Add(Note("未找到需提醒的操作。未配对的工具调用无法判断。"));
            if (grant == null && !observeOnly && HasSession && Flag(session, "hasLargeOutput") && harness != null && Number(harness, "totalRows") > 0)
                Add(Note("工具中已有输出处理记录。先看这次长输出是否确实多余，再考虑新的过滤工具。不同范围的记录无法证明同一段内容被处理过。"));
            foreach (var item in Rows(session, "findings")) {
                Add(Box(Stack(Type(Str(item, "title"), 15, Ink, true),
                    observeOnly ? null : Pad(Type(Str(item, "action"), 14, Green, true), 0, 7),
                    Pad(Type("也要考虑  ·  " + Str(item, "note") + "    记录行  " + Str(item, "lines"), 12, Sub), 0, 6))));
            }
        }

        bool editingFlow;
        string flowText;
        void WorkflowDraft() {
            var draft = Map(session,"flowDraft");
            if (draft == null) return;
            if (Str(draft,"reason") != "") {
                Add(Type(Str(draft,"reason"),12,Sub));
                return;
            }
            var header = Ends(Type("工作流草稿    ·    " + N(draft["count"]) + " 个已核对轮次",15,Ink,true),
                Secondary(editingFlow ? "收起草稿" : "查看工作流草稿", () => { editingFlow = !editingFlow; Draw(); }));
            var panel = Stack(header);
            if (editingFlow) {
                if (flowText == null) flowText = Str(draft,"text");
                var serial = Map(draft,"serial");
                if (serial != null) panel.Children.Add(Pad(Type("按原序完整保留上文回放    ·    新增输入 " + N(serial["fresh"]) +
                    "，沿用上下文 " + N(serial["carried"]) + "，输出 " + N(serial["generated"]) + "。合计 " +
                    N(serial["total"]) + " Token，与回执总量一致。沿用量可能包含必要材料，不能直接算作节省。",13,Ink),0,8));
                panel.Children.Add(Pad(Type("每轮暂作一项，按原序串行。原始草稿有 " + N(draft["missing"]) +
                    " 个数值待补。请核对依赖和应保留的决定、文件。没有推断读写关系。",13,Sub),0,8));
                foreach (var r in Rows(draft,"turns"))
                    panel.Children.Add(Pad(Type(Str(r,"id") + "    行 " + N(r["from"]) + "–" + N(r["to"]) + "    请求 " +
                        N(r["requests"]) + " 次    输入 " + N(r["input"]) + "（含缓存 " + N(r["cached"]) +
                        "）    输出 " + N(r["output"]) + "    " + N(r["duration_ms"]) + " 毫秒",12,Sub),0,4));
                panel.Children.Add(Pad(Type("新输入 prompt 假设首轮全部新增，之后完整保留上轮输入和输出。多请求或缩短时留空。请在下方补齐窗口、传递上限、费用和任务中的空缺。time 用毫秒。cache_weight 未知可保留 null，不能直接用缓存命中率。",13,Sub),0,8));
                panel.Children.Add(Pad(Editor("工作流草稿",flowText,210,30000,v => flowText = v),0,8));
                panel.Children.Add(Pad(Row(ButtonFor("已核对假设，推演",() => {
                    if (flowText.Contains("〔疑似敏感行已隐藏〕") || Secret.IsMatch(flowText)) {
                        Fail("请不要把密钥、登录信息或任务正文填入草稿。"); return;
                    }
                    Request(new {action = "draft-plan",text = flowText, reviewed = true},
                        "请核对 JSON 格式、依赖及待补数值。仅 cache_weight 与 local 可为 null。草稿已保留。",
                        result => {
                            schedule = result;
                            fromExample = Flag(session,"demo");
                            ShowPage(3);
                            scroll.ScrollToEnd();
                        });
                }),Pad(CopyButton("复制工作流草稿",() => flowText),8)),0,8));
                panel.Children.Add(Pad(Type("只在本机推演。不会运行任务或改动会话。切换对话前请自行复制编辑内容。",12,Sub),0,6));
            }
            Add(Box(panel));
        }

        FrameworkElement NextAction() {
            var findings = Rows(session, "findings").ToArray();
            var firstItem = findings.FirstOrDefault();
            var rule = Str(firstItem, "rule");
            string heading = rule == "same-failure" ? "连续 " + N(firstItem["count"]) + " 次遇到相同错误" :
                rule == "same-read" ? "发现 " + N(session["repeats"]) + " 次重复读取相同内容" :
                rule == "large-output" ? "一次命令返回了 " + N(firstItem["bytes"]) + " 字节" :
                "这次没有确认重复操作或长输出";
            string reason = firstItem == null ? "可核对的命令结果 " + N(session["paired"]) + " / " + N(session["shellCalls"]) +
                "。未匹配的结果无法判断。" : "记录行 " + Str(firstItem, "lines") + "    ·    " + Str(firstItem, "note");
            var card = Stack(Ends(Type(heading, 17, Ink, true), Tag(HasSession ? StatusText : "仅供演示")),
                Pad(Type(reason, 13, Sub), 0, 6));
            var peak = Map(session, "peakRound");
            if (peak != null) {
                var elapsed = Number(peak, "durationMs");
                card.Children.Add(Pad(Type("已核对 " + N(peak["checked"]) + " / " + N(Map(session, "tasks")["completed"]) +
                    " 个结束轮次。其中第 " + N(peak["turn"]) + " 轮用量最高，" + N(peak["tokens"]) + " Token" +
                    (elapsed.HasValue ? "，记录耗时 " + N(elapsed.Value / 1000.0) + " 秒" : "") +
                    "（记录行 " + N(peak["from"]) + "–" + N(peak["to"]) + "）。", 13, Ink), 0, 7));
            }
            if (firstItem != null) {
                var actions = findings.GroupBy(item => Str(item, "rule")).Select(group => Str(group.First(), "action"));
                string prompt = "请按原验收标准继续。" + String.Join("", actions) + "最后列出已验证结果和仍未解决的问题。";
                card.Children.Add(Pad(Type(prompt, 14, Green), 0, 10));
                card.Children.Add(Pad(CopyButton("复制到原对话使用", () => prompt), 0, 10));
            } else card.Children.Add(Pad(Type(ContextNote(session), 13, Green), 0, 10));
            if (!tracking) card.Children.Add(Pad(Ends(
                draftRequest == null ? (FrameworkElement)Type("用量高的轮次可能包含必要的复核。", 12, Sub) :
                    Secondary("提取最后一轮，准备交接", ExtractChecked),
                Secondary("换一份对话", () => FindRecent(false))), 0, 10));
            return Box(card);
        }

        FrameworkElement ToolCard(string key, Data report, bool example = false) {
            bool usage = key == "codeburn";
            var tool = Map(tools, key);
            var compatible = Flag(tool, "compatible");
            var content = Stack(Ends(Row(Type(ToolName(key), 17, Ink, true),
                Pad(Tag(tool == null ? "未检测到" : "v" + Str(tool, "version")), 10)),
                example ? (FrameworkElement)Tag("合成示例") : compatible ? ButtonFor(report == null ? "读取一次" : "重新读取", () => RefreshTool(key))
                    : Secondary("导入 JSON", () => Choose(false))),
                Pad(Type(usage ? "今天的 Codex 用量和 API 等价费用，覆盖本机当前账号的项目。" :
                    "近七天已存的输出变化，覆盖本机所有项目。仅查看，不安装或启用优化。", 13, Sub), 0, 7));
            if (!example && !compatible) content.Children.Add(Pad(Type("直接读取需要 Node 26 和已核对的 npm 版本。可导入已有报告。", 12, Warn), 0, 8));
            if (report != null) {
                content.Children.Add(Pad(Type(example ? "不会影响个人数据" : scopes[key], 12, Muted), 0, 15, 0, 5));
                content.Children.Add(Type(ToolStatus(key, report), 15, Ink, true));
                if (!Flag(report, "missing")) {
                    if (usage) {
                        content.Children.Add(Type(N(report["sessions"]) + " 次会话    " + N(report["tokens"]) +
                            " Token    ·    按工具口径估算，实际费用请查账单。", 13, Sub));
                    } else {
                        foreach (var item in Rows(report, "rows")) {
                            long amount = Number(item, "amount").Value;
                            content.Children.Add(Type(Str(item, "provider") + "  ·  " + N(item["operations"]) + " 次操作，" +
                                (amount >= 0 ? "减少 " : "增加 ") + N(Math.Abs(amount)) +
                                (Str(item, "unit") == "tokens" ? " Token" : " 字符") + (Flag(item, "observed") ? "（本地测量）" : "（其他口径）"), 13, Sub));
                        }
                        if (Number(report, "errors") > 0) content.Children.Add(Type(N(report["errors"]) + " 次处理错误", 13, Warn));
                        if (Number(report, "totalRows") > 12) content.Children.Add(Type("仅展示前 12 组", 12, Sub));
                    }
                    if (Flag(report, "warnings")) content.Children.Add(Type("工具报告了警告，快照可能不完整。", 13, Warn));
                }
            }
            return Box(content);
        }
        FrameworkElement ImportCard(string key, Data report, bool example) {
            var content = Stack(Ends(Type(ToolName(key), 17, Ink, true), Tag(example ? "合成示例" : "导入报告")),
                Pad(Type(ToolStatus(key, report), 14, Green, true), 0, 7));
            if (key == "ccam") {
                content.Children.Add(Type("输入 " + N(report["input"]) + "    输出 " + N(report["output"]) +
                    "    读缓存 " + N(report["cacheRead"]) + "    写缓存 " + N(report["cacheWrite"]), 13, Sub));
                content.Children.Add(Type("按 CCAM 的统计范围展示。子智能体数不能证明并行带来了收益。", 12, Sub));
            } else {
                string span = Str(report, "start") == "" ? "无日报" : Str(report, "start") + " 至 " + Str(report, "end");
                content.Children.Add(Type(span + "    共 " + N(report["tokens"]) + " Token，已含缓存读取 " + N(report["cached"]), 13, Sub));
                var peak = Map(report, "peak");
                if (peak != null) content.Children.Add(Type("用量最高的一天  " + Str(peak, "date") + "    " + N(peak["tokens"]) + " Token", 13, Sub));
                if (Number(report, "unpriced") > 0) content.Children.Add(Type(N(report["unpriced"]) + " 次调用缺价，暂不展示费用合计。", 12, Warn));
            }
            return Box(content);
        }
        static string DayReview(Dictionary<string,Data> reports) {
            Data office, usage;
            if (!reports.TryGetValue("agent-office", out office) || !reports.TryGetValue("ccusage", out usage)) return "";
            var left = Map(office, "byDay");
            var right = Map(usage, "byDay");
            if (left == null || right == null) return "";
            int shared = 0, different = 0;
            string firstGap = null, firstDifference = null;
            var days = left.Keys.Union(right.Keys).OrderBy(date => date, StringComparer.Ordinal).ToArray();
            foreach (var day in days) {
                var one = Map(left, day);
                var two = Map(right, day);
                if (one == null || two == null) {
                    if (firstGap == null) firstGap = day + " 只有 " + (one == null ? "ccusage" : "Agent Office") + " 有记录";
                    continue;
                }
                shared++;
                if (Number(one, "tokens") != Number(two, "tokens") || Number(one, "cached") != Number(two, "cached")) {
                    different++;
                    var field = Number(one, "tokens") != Number(two, "tokens") ? "tokens" : "cached";
                    if (firstDifference == null) firstDifference = day + (field == "tokens" ? " 总量" : " 缓存读取") +
                        "分别为 " + N(one[field]) + " 和 " + N(two[field]) + " Token";
                }
            }
            string result = "Agent Office 与 ccusage 共有 " + N(shared) + " 天可核对。";
            if (firstDifference != null) result += N(different) + " 天读数有差异，" + firstDifference + "。";
            else if (shared > 0) result += "这些日期的总量和缓存读取一致。";
            if (firstGap != null) result += "另有 " + N(days.Length - shared) + " 天只有单方记录，" + firstGap + "。";
            return result + "核对时区、账号和项目范围。缺失日期不按零计算，两个来源不相加。";
        }
        string ToolPriority() {
            if (Increased || Number(harness, "errors") > 0) {
                if (HasSession && Flag(session, "hasLargeOutput"))
                    return "本次有长输出，Token Harness 也报告了异常。两者未必对应，先核对过滤前后的同一份结果。";
                return "先核对 Token Harness 的异常记录，比较同一份内容过滤前后的长度和完整性。";
            }
            if (Number(burn, "unpriced") > 0 || (imported.ContainsKey("agent-office") && Number(imported["agent-office"], "unpriced") > 0))
                return "有调用缺价。先对照 Token 和合格产出，暂缓比较费用。";
            if (imported.ContainsKey("ccusage") && Map(imported["ccusage"], "peak") != null)
                return "可以从 " + Str(Map(imported["ccusage"], "peak"), "date") + " 的高用量会话开始体检，核对当天的验收结果。";
            if (imported.ContainsKey("ccam") && Number(imported["ccam"], "subagents") > 0)
                return "CCAM 有子智能体记录。比较协作前，把子任务、交接与复核都计入同一次验收。";
            return "按报告原始日期和账号范围核对。会话预算只使用会话自身的读数。";
        }
        FrameworkElement ReportHints() {
            var tips = Stack(Type(observeOnly ? "报告口径" : "优先核对", 15, Ink, true));
            if (!observeOnly) tips.Children.Add(Pad(Type(ToolPriority(), 13, Green, true), 0, 7));
            var review = DayReview(imported);
            if (review != "") tips.Children.Add(Pad(Type(review, 13, Sub), 0, 7));
            if (tips.Children.Count == 1) tips.Children.Add(Pad(Type("日期和项目范围以原报告为准。", 13, Sub), 0, 7));
            return Box(tips);
        }
        void Sources() {
            var entry = Entry("会话提醒值", budgetText);
            entry.TextChanged += (sender, args) => budgetText = entry.Text;
            var save = ButtonFor("更新提醒", () => {
                long parsed;
                if (budgetText.Trim() == "") budget = null;
                else if (Whole(budgetText, out parsed) && parsed > 0) budget = parsed;
                else { Fail("请填正整数，留空可关闭提醒。"); return; }
                ShowPage(4);
            });
            Add(Box(Stack(Type("本次会话的 Token 提醒值", 16, Ink, true),
                Pad(Type("只提醒，不会停用 AI。切换会话时保留，退出工作台后清除。示例会话不触发。", 13, Sub), 0, 6),
                Pad(Ends(Pad(Box(entry, Wash, 0, 7), 0, 0, 12), save), 0, 13),
                Pad(Type(budget.HasValue ? "当前提醒值  " + N(budget) + (Exceeded ? "  ·  已达到" : HasSession && !Observed.HasValue ? "  ·  用量待核对" : "") :
                    "当前未设置提醒", 13, Exceeded ? Warn : Green, true), 0, 8))));
            Add(Ends(Section("补充报告", "按需读取或导入，最多五种来源。单独核对，不加入项目统计。"),
                examples.Count > 0 ? Secondary("返回我的报告", () => { examples.Clear(); Draw(); }) :
                    Secondary("查看五份示例", ShowExamples)));
            if (examples.Count > 0) {
                Add(Note("当前只预览合成报告，个人快照仍保留。示例不会触发预算或参与决策。"));
                var review = DayReview(examples);
                if (review != "") Add(Note(review));
                foreach (var item in examples)
                    Add(item.Key == "codeburn" || item.Key == "token-harness" ? ToolCard(item.Key, item.Value, true) : ImportCard(item.Key, item.Value, true));
            } else {
                if (scopes.Count > 0) Add(ReportHints());
                foreach (var item in imported) Add(ImportCard(item.Key, item.Value, false));
                if (imported.Count < 3)
                    Add(Note("还支持 Agent Office 的用量报告、ccusage 的 Codex 每日报告、CCAM 的 analytics 汇总。直接拖入即可，无需启动服务。"));
                Add(ToolCard("codeburn", burn));
                Add(ToolCard("token-harness", harness));
            }
            Add(Secondary("清除本窗口数据，返回首页", () => {
                PauseProject();
                projectStats = null;
                examples.Clear();
                imported.Clear();
                observeOnly = estimates = false;
                burn = harness = comparison = schedule = advice = reference = null;
                referenceKey = referenceAction = null;
                scopes.Clear();
                budget = null;
                first = second = overhead = delta = budgetText = "";
                workMode = "balanced";
                relation = 3;
                ClearWork();
                SetSession(null);
                ShowPage(5);
            }));
        }
    }
}
