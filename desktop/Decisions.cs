using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Data = System.Collections.Generic.Dictionary<string,object>;

namespace ForkGauge {
    partial class Desk {
        static bool Whole(string raw, out long value) {
            return long.TryParse(raw.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value) &&
                value >= -9007199254740991L && value <= 9007199254740991L;
        }
        void Example(string file) { LoadPath(Path.Combine(Folder, "examples", file + ".json")); }

        void CopyText(string text) {
            try { Clipboard.SetText(text); Title = "ForkGauge   /   建议已复制，未发送"; }
            catch (System.Runtime.InteropServices.COMException) { Fail("剪贴板暂时不可用，请稍后重试。"); }
        }
        void Efficiency() {
            RunLedger();
            if (compactInstall) {
                if (runs.Count == 0) Add(Note("本窗口还没有处理任务。"));
                Add(Secondary("回到首页", () => Navigate(5)));
                return;
            }
            if (SnapshotsOnly || session == null) {
                Add(SessionPicker());
                CompareCard();
                return;
            }
            if (tracking) {
                var tasks = Map(session, "tasks");
                var text = "已结束 " + N(Number(tasks, "completed")) + " 轮，正在进行 " + N(Number(tasks, "open")) +
                    " 轮。合格项数需按验收结果确认，不能从轮次推断。";
                if (Number(tasks, "meanDurationMs").HasValue)
                    text += " 已结束轮次平均 " + N(Convert.ToDouble(tasks["meanDurationMs"]) / 1000) + " 秒，不含未记录的人工时间。";
                Add(Box(Stack(Section("先固定记录，再核对成果", text), ButtonFor("暂停并登记产出", Freeze))));
                if (!Observed.HasValue) Add(EvidenceGap());
                CompareCard();
                return;
            }
            var input = Entry("合格项数", accepted);
            var duration = Entry("总用时", minutes);
            var acknowledged = new CheckBox {
                Content = "这份会话只包括同类工作，已经计入失败、重试和复核。",
                Foreground = Paint(Sub), IsChecked = confirmed, FontSize = 13
            };
            var output = Stack();
            Action invalidate = () => {
                accepted = input.Text;
                minutes = duration.Text;
                confirmed = acknowledged.IsChecked == true;
                productivity = null;
                comparable = triedAdvice = false;
                output.Children.Clear();
            };
            input.TextChanged += (sender, args) => invalidate();
            duration.TextChanged += (sender, args) => invalidate();
            acknowledged.Click += (sender, args) => invalidate();
            var submit = ButtonFor("计算单位产出", () => {
                long count, elapsed = 0;
                if (!Whole(accepted, out count) || count < 0 || count > 1000000 ||
                    (minutes.Trim() != "" && (!Whole(minutes, out elapsed) || elapsed <= 0))) {
                    Fail("请填合格项数（含 0），总用时可留空或填写正整数分钟。"); return;
                }
                if (session["total"] == null && elapsed == 0) {
                    Fail("暂时没有可核对的总量。可填实际用时计算每小时产出，或等完整记录后再试。"); return;
                }
                if (!confirmed) { Fail("混合了不同难度或漏掉返工的记录无法比较。请先确认统计范围。"); return; }
                var baseline = reference != null && referenceKey != sessionKey && sessionKey != null && Str(session, "status") == "verified"
                    ? new { tokens = reference["tokens"], accepted = reference["accepted"] } : null;
                Request(new { action = "productivity", accepted = count, tokens = session["total"], reference = baseline,
                    minutes = elapsed == 0 ? (long?)null : elapsed }, "请检查数量及时间。", value => {
                    productivity = value;
                    ShowPage(2);
                });
            });
            var explanation = "使用当前会话的 " + N(session["total"]) + " Token。按同一种验收标准计数，例如通过检查的同类表格。";
            if (session["total"] == null) explanation = "会话计量不完整，只能按已填写的时间计算每小时产出。";
            Add(Box(Stack(Section("这次完成了多少合格的工作？", explanation),
                Columns(Field("验收通过的项数", input), Field("总用时（分钟，可选）", duration)),
                Pad(acknowledged, 0, 14, 0, 15), submit)));
            if (productivity != null) {
                output.Children.Add(Columns(Metric("每百万 Token", N(productivity["perMillion"]), "合格项数", "\uE9F9"),
                    Metric("每项平均消耗", N(productivity["perTask"]), "Token / 合格项", "\uE7C1"),
                    Metric("每小时产出", N(productivity["hourly"]), "合格项数", "\uE916")));
                output.Children.Add(Pad(Type("按你确认的数量计算。换算值不能预测实际可完成项数。", 12, Sub), 0, 8));
            }
            if (HasSession) output.Children.Add(Pad(ReferenceCard(), 0, 12));
            Add(output);
            CompareCard();
        }
        string NextExperiment() {
            if (observeOnly) return "";
            if (Str(advice, "choice") == "parallel")
                return "把两个可独立验收的部分分开做，并把交接、子任务和复核一起计入。";
            var top = Rows(session, "findings").FirstOrDefault();
            if (top != null) return Str(top, "action");
            var decision = Str(StrategyNow, "decision");
            if (decision == "compact" || decision == "handoff") return Advice[decision] + "。先保存验收标准和关键决定。";
            return "沿用同一验收标准，先给改动和检查结果，按需展开原文。";
        }
        FrameworkElement ReferenceCard() {
            bool ready = productivity != null && Number(productivity, "accepted") > 0 &&
                Number(session, "total") > 0 && Str(session, "status") == "verified";
            if (sessionKey == null) return Note("缺少会话身份，无法排除同一份记录被重复比较。此处只显示本次产出。");
            if (reference == null) {
                if (!ready) return Note("两次工作对照需要两份用量核对一致的独立会话，每份至少有一项通过验收。");
                var experiment = NextExperiment();
                return Box(Ends(Stack(Type("和另一次工作比较", 15, Ink, true),
                    Type("将当前数字和建议暂存为参照，再选另一份独立会话。只在本窗口有效。", 13, Sub),
                    experiment.Length == 0 ? null : Pad(Type("下次可试  ·  " + experiment, 13, Green), 0, 7)),
                    Secondary("设为参照", () => {
                        reference = new Data(productivity);
                        reference["tokens"] = session["total"];
                        referenceAction = experiment;
                        referenceKey = sessionKey;
                        comparable = false;
                        ShowPage(2);
                    })));
            }
            var area = Stack(Ends(Type("参照记录    每项 " + N(reference["perTask"]) + " Token    ·    通过 " +
                N(reference["accepted"]) + " 项", 14, Ink, true), Secondary("取消对照", () => {
                    reference = null;
                    referenceKey = referenceAction = null;
                    comparable = false;
                    ShowPage(2);
                })));
            bool hasExperiment = !observeOnly && !String.IsNullOrEmpty(referenceAction);
            if (hasExperiment) area.Children.Add(Pad(Type("上次建议  ·  " + referenceAction, 13, Sub), 0, 6));
            if (string.Equals(sessionKey, referenceKey, StringComparison.OrdinalIgnoreCase)) {
                area.Children.Add(Pad(Type("当前与参照是同一份会话。复制或改名仍不能对照。", 13, Sub), 0, 6));
                area.Children.Add(Pad(ButtonFor("选择另一份会话", () => Choose(true)), 0, 12));
            } else if (!ready) {
                area.Children.Add(Type("请登记本次合格项数。缺少双源核对或没有合格项时，暂停比较。", 13, Sub));
            } else if (!comparable) {
                area.Children.Add(Type("请确认两次工作难度相近、验收标准相同，记录互不重叠且没有漏记其他会话的开销。", 13, Sub));
                if (hasExperiment) {
                    var applied = new CheckBox { Content = "这次尝试了上面的建议（可选）", Foreground = Paint(Sub),
                        FontSize = 13, IsChecked = triedAdvice };
                    applied.Click += (sender, args) => triedAdvice = applied.IsChecked == true;
                    area.Children.Add(Pad(applied, 0, 10));
                }
                area.Children.Add(Pad(ButtonFor("条件一致，查看差异", () => { comparable = true; ShowPage(2); }), 0, 10));
            } else {
                var result = Change("每项 Token", "perTask") + "    " + Change("每小时合格项", "hourly");
                area.Children.Add(Pad(Type(result, 15, Green, true), 0, 10));
                var check = Map(productivity, "check");
                if (check != null) {
                    var direction = Str(check, "direction");
                    var verdict = direction == "lower" ? "单位用量下降" : direction == "higher" ? "单位用量上升" : "单位用量持平";
                    var target = Number(check, "limit");
                    var threshold = target.HasValue ? "同样通过 " + N(productivity["accepted"]) +
                        " 项时，总量最多 " + N(target) + " Token 才比参照省。本次用了 " + N(session["total"]) + " Token。" : "";
                    area.Children.Add(Pad(Type((triedAdvice && hasExperiment ? "已尝试上次建议，" : "本次对照，") + verdict + "。" + threshold,
                        13, direction == "higher" ? Warn : Sub), 0, 7));
                }
                area.Children.Add(Pad(Type("仅描述这两份记录。一次对照无法证明变化由某个工具或建议引起。", 12, Sub), 0, 6));
            }
            return Box(area);
        }
        string Change(string label, string key) {
            if (reference[key] == null || productivity[key] == null) return label + "缺少数据";
            double percent = (Convert.ToDouble(productivity[key]) / Convert.ToDouble(reference[key]) - 1) * 100;
            return label + (Math.Abs(percent) < .005 ? "基本持平" : (percent > 0 ? "增加 " : "减少 ") + N(Math.Abs(percent)) + "%");
        }
        void CompareCard() {
            Add(Box(Ends(Stack(Type("换一种工作方式，结果如何？", 16, Ink, true),
                Type("独立对照两种策略，检查验收、返工、耗时和用量。", 13, Sub)),
                Row(Pad(Secondary("看示例", () => Example("paired")), 0, 0, 8),
                    Secondary("导入配对记录", () => Choose(false))))));
            if (comparison != null) Pairs();
        }

        static readonly Dictionary<string,string> Reasons = new Dictionary<string,string> {
            {"control_mismatch", "对照条件不同"}, {"open_or_incomplete", "未收尾或有缺项"},
            {"acceptance_failed", "验收未通过"}, {"budget_exceeded", "超过预算"},
            {"usage_unresolved", "用量不完整"}, {"reused_observation", "两组共用了请求记录"},
            {"no_local_tasks", "未指定可替代步骤"}, {"window", "超出上下文限制"},
            {"packet_limit", "交接内容超限"}, {"no_safe_wave", "未找到独立分组"}
        };
        static string Reason(string key) { return Reasons.ContainsKey(key) ? Reasons[key] : "条件不满足"; }
        void Pairs() {
            var report = comparison;
            var content = Stack(Ends(Type("策略复核", 16, Ink, true), Tag(Flag(report, "synthetic") ? "合成对照" : "用户报告")),
                Pad(Type("可比 " + N(report["comparable"]) + " / " + N(report["pairs"]) + " 组。与上方登记单独计算。", 13, Sub), 0, 6));
            foreach (var arm in Rows(report, "arms")) {
                content.Children.Add(Pad(Type(Str(arm, "name") + "    " + N(arm["tokens"]) + " Token    " +
                    N(arm["passed"]) + " 项通过    " + N(arm["retries"]) + " 次返工    " + N(arm["elapsed_ms"]) +
                    " 毫秒    每百万 Token 通过 " + N(arm["perMillion"]) + " 项", 13, Ink), 0, 10));
            }
            var diff = Number(report, "tokenDifference");
            var time = Number(report, "timeDifference");
            var fragile = Number(report, "fragile");
            string result;
            if (diff.HasValue) {
                result = "后一方案" + (diff == 0 ? "用量持平" : (diff > 0 ? "少用 " : "多用 ") + N(Math.Abs(diff.Value)) + " Token") +
                    (time.HasValue ? (time == 0 ? "，耗时持平" : (time > 0 ? "，快 " : "，慢 ") + N(Math.Abs(time.Value)) + " 毫秒。") : "，耗时未知。");
                if (fragile > 0) result += " 有 " + N(fragile) + " 组能单独改变用量结论，不能据此推广。";
                else result += " 只描述当前样本。";
            } else result = "暂缓比较总量。原因包括" + string.Join("、", ((System.Collections.IEnumerable)report["reasons"]).Cast<string>().Select(Reason)) + "。";
            content.Children.Add(Pad(Note(result, fragile > 0 || !diff.HasValue), 0, 11));
            Add(Box(content));
        }

        void ResetScenario() {
            first = second = overhead = delta = "";
            relation = 3;
            estimates = false;
            advice = null;
        }
        FrameworkElement StrategyBasis() {
            var current = StrategyNow;
            var info = Stack(Ends(Type("上下文  ·  " + Advice[Str(current, "decision")], 16, Ink, true),
                Secondary("查看体检", () => ShowPage(1))),
                Pad(Type(Str(current, "reason"), 14, Sub), 0, 6));
            var context = Map(session, "contextAdvice");
            if (context != null)
                info.Children.Add(Pad(Type("最近输入 " + N(context["last"]) + " / 窗口 " + N(context["window"]) +
                    "  ·  约 " + (Convert.ToDouble(context["ratio"]) * 100).ToString("0.#") +
                    "%。这只是最近一次请求的比例。", 13, Sub), 0, 6));
            if (Str(current, "breakEven") != "") info.Children.Add(Pad(Type("回本条件  ·  " +
                Str(current, "breakEven"), 13, Green, true), 0, 7));
            var collaboration = Map(session, "collaboration");
            info.Children.Add(Pad(Type(Flag(collaboration, "used") ?
                "检测到协作事件。请一并核对其他智能体的开销，单份会话可能不完整。" :
                "未检测到已知的派工事件，无法确认是否还有其他智能体在工作。", 13, Sub), 0, 8));
            var alternatives = Map(StrategyNow, "alternatives");
            var local = Map(alternatives, "local");
            if (local != null) {
                info.Children.Add(Pad(Type("可选本地脚本  ·  " + Str(local, "reason"), 13, Green), 0, 9));
                if (Str(local, "breakEven") != "")
                    info.Children.Add(Pad(Type("回本条件  ·  " + Str(local, "breakEven"), 13, Green, true), 0, 7));
            } else if (Flag(session, "hasLargeOutput")) {
                info.Children.Add(Pad(Type("可选本地脚本  ·  若重复步骤只是计数、筛选或比对，可先用固定规则处理，再抽查原文。只有省下的重复工作超过编写、维护和复核成本才值得。", 13, Green), 0, 9));
            }
            return Box(info);
        }
        void Strategy() {
            if (session != null && !SnapshotsOnly && !observeOnly) Add(StrategyBasis());
            if (observeOnly) {
                Add(Box(Ends(Type("已选择仅观察。工作方式建议已隐藏。", 14, Sub), Secondary("显示建议", () => { observeOnly = false; Draw(); }))));
                return;
            }
            var choices = Stack(Section("两项工作能分开做吗？", "不需要估算耗时或额外 Token。只给建议，不会自动派工。"),
                Preference(),
                Pad(Type("任务关系", 13, Sub), 0, 14, 0, 6),
                Segments(new[] { "各自独立", "后项依赖前项", "改同一份内容", "暂不确定" }, relation,
                    index => { relation = index; advice = null; estimates = false; Draw(); }));
            var verdict = Stack();
            string key = new[] { "independent", "depends", "shared", "unknown" }[relation];
            if (advice == null) advice = Map(Map(presets, workMode), key);
            if (relation == 0)
                choices.Children.Add(Pad(Secondary(estimates ? "收起详细比较" : "详细比较（可选）",
                    () => { estimates = !estimates; advice = null; Draw(); }), 0, 14));
            if (relation == 0 && estimates) {
                var values = new[] { first, second, overhead, delta };
                var names = new[] { "任务一（分钟）", "任务二（分钟）", "交接与复核（分钟）", "额外 Token（可选）" };
                var inputs = values.Select((value, index) => Entry(names[index], value)).ToArray();
                foreach (var field in inputs) field.TextChanged += (sender, args) => {
                    first = inputs[0].Text;
                    second = inputs[1].Text;
                    overhead = inputs[2].Text;
                    delta = inputs[3].Text;
                    advice = null;
                    verdict.Children.Clear();
                };
                choices.Children.Add(Pad(Columns(inputs.Select((input, index) => Field(names[index], input)).ToArray()), 0, 18));
                choices.Children.Add(Pad(Type("估计并行比串行多出的总用量，包含重读、派工和返工。更省填负数，不清楚就留空。", 12, Sub), 0, 7));
                choices.Children.Add(Pad(ButtonFor("比较两种安排", () => {
                    long left, right, cost, extra = 0;
                    if (!Whole(first, out left) || !Whole(second, out right) || !Whole(overhead, out cost) ||
                        (delta.Trim() != "" && !Whole(delta, out extra)) || left <= 0 || right <= 0 || cost < 0) {
                        Fail("请填写两项正整数分钟和非负的交接分钟数。额外 Token 可留空或填整数。"); return;
                    }
                    Request(new { action = "cooperate", relation = "independent",
                        mode = workMode, first = left, second = right,
                        overhead = cost, delta = delta.Trim() == "" ? (long?)null : extra },
                        "估时超出范围，请检查输入。", value => { advice = value; ShowPage(3); });
                }), 0, 14));
            }
            Add(Box(choices));
            if (advice != null) {
                var title = new Dictionary<string,string> { {"parallel", "可考虑并行"}, {"serial", "建议按顺序做"},
                    {"unknown", "暂时无法判断"}, {"conditional", "并行的回本条件"}, {"tradeoff", "更快与更省不能兼得"} };
                var card = Stack(Type(title[Str(advice, "choice")], 17, Green, true),
                    Pad(Type(Str(advice, "reason"), 14, Ink), 0, 6));
                if (advice.ContainsKey("serial")) {
                    card.Children.Add(Pad(Type("串行约 " + N(advice["serial"]) + " 分钟    并行约 " + N(advice["parallel"]) +
                        " 分钟    ·    交接与复核低于 " + N(advice["breakEven"]) + " 分钟才更快。", 13, Sub), 0, 9));
                    card.Children.Add(Pad(Type("按两名智能体同时开始、同一验收标准推算。时间优势不代表质量或额度改善。", 12, Sub), 0, 5));
                    if (Number(advice, "difference") > 0 && Number(advice, "delta") > 0) {
                        double marginal = Convert.ToDouble(advice["delta"]) / Convert.ToDouble(advice["difference"]);
                        card.Children.Add(Pad(Type("每提前一分钟，预计多用 " + N(marginal) + " Token。", 13, Green, true), 0, 6));
                    }
                }
                verdict.Children.Add(Box(card, "#E3F4ED", 18, 12, null));
            }
            Add(verdict);
            Add(Ends(Type("完成后，按同一验收标准核对实际效果。", 13, Sub), Secondary("去核对产出", () => ShowPage(2))));
            Add(Box(Ends(Stack(Type("多步任务推演", 16, Ink, true),
                Type("比较继续、压缩、交接、并行和本地脚本。", 13, Sub)),
                Row(Pad(Secondary("看示例", () => Example("workflow")), 0, 0, 8),
                    Secondary("导入工作流", () => Choose(false))))));
            if (schedule != null) Flow();
        }
        void Flow() {
            var report = schedule;
            var content = Stack(Ends(Type("依赖与分组", 16, Ink, true), Tag(fromExample ? "合成推演" : "情景推演")),
                Pad(Type(Str(report, "waves"), 14, Green, true), 0, 8),
                Pad(Type("同组可同时开始，箭头表示先后顺序。以下时间和用量均来自工作流假设。", 12, Sub), 0, 4));
            foreach (var plan in Rows(report, "alternatives")) {
                var label = plan["time"] == null ? Reason(Str(plan, "reason")) :
                    N(plan["tokens"]) + " Token    " + N(plan["time"]) + " 时间单位";
                content.Children.Add(Pad(Ends(Type(Str(plan, "name"), 14), Type(label, 13, Sub)), 0, 8));
            }
            string status = Str(report, "status");
            if (status == "unknown_weight" || status == "infeasible") {
                content.Children.Add(Pad(Note(status == "unknown_weight" ? "未提供缓存权重，不给出最优建议。" : "没有满足限制的方案。", true), 0, 12));
            } else {
                content.Children.Add(Pad(Type("按" + (Str(report, "objective") == "time" ? "时间" : "加权用量") +
                    "优先。权重表示缓存输入相对成本，与缓存命中率不同。", 13, Sub), 0, 16));
                foreach (var range in Rows(report, "intervals").Take(20))
                    content.Children.Add(Pad(Type(Str(range, "from") + "–" + Str(range, "to") + "‰    " +
                        Str(range, "name") + "    " + Str(range, "steps"), 13, Green), 0, 7));
                if (Rows(report, "intervals").Count() > 20) content.Children.Add(Type("此处只列前 20 个区间。", 12, Sub));
            }
            Add(Box(content));
        }
    }
}
