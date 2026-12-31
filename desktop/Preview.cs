#if PREVIEW
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Collections.Generic;
using System.Linq;

namespace ForkGauge {
    partial class Desk {
        void RenderPage(int index, string path, int width, int height, string fixtureRoot = null) {
            ShowPage(index);
            surface.Measure(new Size(width, height));
            surface.Arrange(new Rect(0, 0, width, height));
            surface.UpdateLayout();
            if (scroll.ExtentWidth > scroll.ViewportWidth + 2) throw new Exception("Horizontal overflow");
            if (path == null) return;
            var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            var labels = new Dictionary<TextBlock,string>();
            try {
                if (fixtureRoot != null) {
                    foreach (var label in Descendants(surface).OfType<TextBlock>().Where(t => t.Text.Contains(fixtureRoot))) {
                        labels.Add(label,label.Text);
                        label.Text = label.Text.Replace(fixtureRoot,@"C:Demo");
                    }
                    surface.UpdateLayout();
                }
                target.Render(surface);
            } finally {
                foreach (var pair in labels) pair.Key.Text = pair.Value;
                surface.UpdateLayout();
            }
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(target));
            using (var stream = new FileStream(Path.Combine(path, "page" + index + ".png"), FileMode.CreateNew))
                encoder.Save(stream);
        }
        IEnumerable<DependencyObject> Descendants(DependencyObject parent) {
            for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++) {
                var child = VisualTreeHelper.GetChild(parent, index);
                yield return child;
                foreach (var nested in Descendants(child)) yield return nested;
            }
        }
        void ClickTest(string name) {
            var button = Descendants(body).OfType<Button>().Single(item =>
                System.Windows.Automation.AutomationProperties.GetName(item) == name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var until = DateTime.Now.AddSeconds(10);
            while ((!surface.IsEnabled || directJob != null) && DateTime.Now < until)
                Dispatcher.Invoke(DispatcherPriority.Background, new Action(() => {}));
            if (!surface.IsEnabled || directJob != null || feedback != null) throw new Exception("Click failed: " + name + " " + feedback);
        }
        int Check(string[] args) {
            SynchronizationContextSetup();
            var path = args.Length > 0 ? args[0] : null;
            if (path != null) Directory.CreateDirectory(path);
            if (page != 5 || session != null) throw new Exception("Unexpected session at launch");
            RenderPage(5, path, 1110, 770);
            if (Seen("5,220") || !Seen("查看最近对话") || !Seen("粘贴或打开日志") || !Seen("生成交接稿") || !Seen("填写任务"))
                throw new Exception("Start page");
            RenderPage(5, null, 880, 535);
            ClickTest("试用示例");
            RenderPage(0, path, 1110, 770);
            ClickTest("查看体检");
            if (page != 1) throw new Exception("Navigation");
            RenderPage(1, path, 1110, 1130);
            ClickTest("查看工作流草稿");
            RenderPage(1,null,880,535);
            if (!Seen("已核对轮次") || !flowText.Contains("\"prompt\": null") ||
                flowText.Contains("notes.md") || flowText.Contains("Fixture unavailable")) throw new Exception("Flow draft privacy");
            if (path != null) {
                var draftFolder = Path.Combine(path,"flow-draft");
                Directory.CreateDirectory(draftFolder);
                RenderPage(1,draftFolder,1110,850);
            }
            var originalFlow = flowText;
            EditorNamed("工作流草稿").Text = File.ReadAllText(Path.Combine(Folder,"examples","workflow.json"));
            ClickTest("已核对假设，推演");
            if (page != 3 || schedule == null || !fromExample) throw new Exception("Draft to solver");
            schedule = null;
            flowText = originalFlow;
            editingFlow = false;
            Console.WriteLine("Draft: reconciled counters, missing prompt on multiple requests, no tool text, edit to solver OK");
            accepted = "2";
            minutes = "15";
            confirmed = true;
            RenderPage(2, null, 1110, 770);
            ClickTest("计算单位产出");
            if (Number(productivity, "perTask") != 2610) throw new Exception("Productivity");
            RenderPage(2, null, 1110, 770);
            ClickTest("看示例");
            if (Number(comparison, "tokenDifference") != 230) throw new Exception("Replay");
            RenderPage(2, path, 1110, 950);
            RenderPage(3, null, 1110, 770);
            if (!Seen("可选本地脚本") || !Seen("回本条件")) throw new Exception("Local script option");
            first = "18";
            second = "10";
            overhead = "7";
            delta = "340";
            ClickTest("各自独立");
            RenderPage(3, null, 1110, 770);
            if (Str(advice, "choice") != "conditional" || Descendants(body).OfType<TextBox>().Any()) throw new Exception("No estimates needed");
            ClickTest("详细比较（可选）");
            RenderPage(3, null, 1110, 770);
            ClickTest("比较两种安排");
            if (Str(advice, "choice") != "tradeoff") throw new Exception("Tradeoff");
            RenderPage(3, null, 1110, 770);
            ClickTest("看示例");
            if (Str(schedule, "status") != "conditional") throw new Exception("Schedule");
            RenderPage(3, path, 1110, 930);
            RenderPage(4, path, 1110, 770);
            for (int index = 0; index < 5; index++) RenderPage(index, null, 880, 535);
            ClickTest("清除本窗口数据，返回首页");
            if (page != 5 || session != null || productivity != null || advice != null) throw new Exception("Reset");
            SetTool(new Dictionary<string,object> { { "source", "codeburn" }, { "tokens", 1500 }, { "estimated", 0.15 },
                { "currency", "USD" }, { "calls", 2 }, { "sessions", 1 }, { "unpriced", 0 } }, "测试");
            RenderPage(0, null, 1110, 770);
            if (!SnapshotsOnly || Descendants(body).OfType<TextBlock>().Any(text => text.Text == "5,220"))
                throw new Exception("Synthetic numbers mixed with imported data");
            var local = new Dictionary<string,object>(sample);
            local["demo"] = false;
            local["matchKey"] = "synthetic-first";
            SetSession(local);
            accepted = "3";
            minutes = "60";
            confirmed = true;
            RenderPage(2, null, 1110, 770);
            ClickTest("计算单位产出");
            RenderPage(2, null, 1110, 770);
            ClickTest("设为参照");
            RenderPage(2, null, 1110, 770);
            if (!Seen("同一份会话") || !Seen("上次建议")) throw new Exception("Reference identity");
            local["matchKey"] = "synthetic-second";
            SetSession(local);
            accepted = "6";
            minutes = "60";
            confirmed = true;
            RenderPage(2, null, 1110, 770);
            ClickTest("计算单位产出");
            RenderPage(2, null, 1110, 770);
            ClickTest("条件一致，查看差异");
            RenderPage(2, null, 1110, 770);
            if (!Seen("最多 10,439 Token") || !Seen("单位用量下降")) throw new Exception("Accepted-unit threshold");
            if (Change("", "perTask") != "减少 50%" || Change("", "hourly") != "增加 100%") throw new Exception("Reference");
            budgetText = "5000";
            RenderPage(4, null, 1110, 770);
            ClickTest("更新提醒");
            if (!Exceeded) throw new Exception("Budget");
            SetSession(sample);
            burn = harness = comparison = schedule = reference = null;
            scopes.Clear();
            RenderPage(4, null, 1110, 770);
            ClickTest("查看五份示例");
            if (examples.Count != 5 || scopes.Count != 0 || Increased) throw new Exception("Report isolation");
            RenderPage(4, null, 880, 535);
            if (!Seen("CCAM") || !Seen("Agent Office") || !Seen("ccusage") || !Seen("有模型缺价")) throw new Exception("Report coverage");
            if (!Seen("共有 1 天可核对") || !Seen("2025-01-03 只有 ccusage")) throw new Exception("Report periods");
            var bucket = Map(Map(examples["agent-office"], "byDay"), "2025-01-02");
            bucket["cached"] = 0;
            if (!DayReview(examples).Contains("缓存读取分别为 0 和 1,200")) throw new Exception("Report cache");
            bucket["tokens"] = 1500;
            if (!DayReview(examples).Contains("总量分别为 1,500 和 2,000")) throw new Exception("Report mismatch");
            ClickTest("返回我的报告");
            if (examples.Count != 0) throw new Exception("Report exit");
            VerifyTracking(path);
            VerifyTasks(path);
            VerifyDirect(path);
            VerifyProjects(path);
            Console.WriteLine("9 pages, 2 sizes, local tasks, two simulated workers, navigation, watch, modes, productivity, tradeoff, replay, schedule, reset, isolation, 5 reports, reference and budget OK");
            return 0;
        }
        static int FixtureAgent() {
            Console.InputEncoding = Console.OutputEncoding = System.Text.Encoding.UTF8;
            string prompt = Console.In.ReadToEnd();
            if (!prompt.Contains("核对三项材料")) return 2;
            string answer = prompt.Contains("独立复核者") && prompt.Contains("第一份成稿") ? "核对完成，修订稿" : "第一份成稿";
            var serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
            Console.WriteLine(serializer.Serialize(new { type = "item.completed", item = new { type = "agent_message", phase = "final_answer", text = answer } }));
            Console.WriteLine(serializer.Serialize(new { type = "turn.completed", usage = new { input_tokens = 40, cached_input_tokens = 30, output_tokens = 10 } }));
            return 0;
        }
        TextBox EditorNamed(string name) {
            return Descendants(body).OfType<TextBox>().Single(field => System.Windows.Automation.AutomationProperties.GetName(field) == name);
        }
        void SimulateWorker() {
            var request = RunWorker(AgentPrompt(stage == 2));
            var until = DateTime.UtcNow.AddSeconds(15);
            while (!request.IsCompleted && DateTime.UtcNow < until)
                Dispatcher.Invoke(DispatcherPriority.Background, new Action(() => {}));
            if (!request.IsCompleted || request.IsFaulted || worker != null || agentStatus != "") throw new Exception("Offline worker process");
        }
        void VerifyTasks(string path) {
            RenderPage(5, null, 880, 535);
            ClickTest("查看最近对话");
            RenderPage(1, null, 880, 535);
            if (!Seen("指定线程") || HasSession) throw new Exception("Recent metadata");
            ClickTest("检查这一份");
            RenderPage(1, null, 880, 535);
            if (!Seen("第 1 轮用量最高") || !Seen("850") || !Seen("1.3 秒") || Seen("5,220")) throw new Exception("Selected turn");
            RenderPage(5, null, 880, 535);
            ClickTest("粘贴或打开日志");
            RenderPage(6, null, 880, 535);
            string raw = String.Join("\n", Enumerable.Repeat("正在检查依赖", 80)) + "\nError: fixture unavailable\npassword=hidden-demo\nexit code 1";
            EditorNamed("原始日志").Text = raw;
            ClickTest("精简日志");
            RenderPage(6, path, 1110, 770);
            if (!logResult.Contains("×80") || !logResult.Contains("L81  Error") || logResult.Contains("hidden-demo") ||
                !logResult.Contains("exit code 1") || logResult.Length >= raw.Length) throw new Exception("Log cleanup");
            Console.WriteLine("Synthetic log: " + raw.Length + " -> " + logResult.Length + " characters");
            ClickTest("用结果准备分工单");
            RenderPage(8, null, 880, 535);
            if (stage != 0 || worker != null || !assignment.Contains("L81  Error") || assignment.Contains("hidden-demo"))
                throw new Exception("Log transfer");
            ResetAgents();
            RenderPage(6, null, 880, 535);
            EditorNamed("原始日志").Text = "one line";
            if (logResult.Length != 0) throw new Exception("Old log result");
            ClickTest("精简日志");
            if (logResult != "one line") throw new Exception("Log grew");
            string review;
            string passed = String.Join("\n", Enumerable.Range(1, 45).Select(index => "✔ handles failed statements and error " + index));
            string summary = "ℹ tests 45\nℹ pass 45\nℹ fail 0";
            string shortTests = Condense(passed + "\n" + summary, out review);
            if (!shortTests.Contains("ℹ fail 0") || !review.Contains("0 种错误") || shortTests.Length >= passed.Length)
                throw new Exception("Passing tests misclassified");
            string manyErrors = String.Join("\n", Enumerable.Range(1, 50).Select(index => "✖ expected fixture missing for test " + index));
            if (!Condense(manyErrors, out review).Contains("请查看原文")) throw new Exception("Missing alert warning");
            string file = Path.Combine(Environment.GetEnvironmentVariable("CODEX_HOME"), "synthetic.log");
            File.WriteAllText(file, raw);
            LoadPath(file);
            if (!logResult.Contains("×80") || File.ReadAllText(file) != raw) throw new Exception("Log file");
            RenderPage(5, null, 880, 535);
            ClickTest("生成交接稿");
            RenderPage(7, null, 880, 535);
            ClickTest("从对话提取");
            RenderPage(7, null, 880, 535);
            ClickTest("提取这一份");
            RenderPage(7, path, 1110, 770);
            if (!handoffResult.Contains("整理对照表") || !handoffResult.Contains("已检查两行") ||
                !Seen("考虑压缩后继续") || handoffResult.Contains("hidden-demo")) throw new Exception("Handoff");
            RenderPage(7, null, 880, 535);
            EditorNamed("任务与进度").Text = "下一步补一行";
            ClickTest("整理成交接稿");
            if (!handoffResult.Contains("补一行") || handoffResult.Contains("整理对照表") || handoffContext != "") throw new Exception("Handoff update");
            RenderPage(7, null, 880, 535);
            ClickTest("清空草稿");
            RenderPage(1, null, 880, 535);
            ClickTest("提取最后一轮，准备交接");
            if (page != 7 || !handoffResult.Contains("整理对照表")) throw new Exception("Selected session transfer");
            RenderPage(5, null, 880, 535);
            ClickTest("填写任务");
            RenderPage(8, null, 880, 535);
            EditorNamed("任务与验收要求").Text = "核对三项材料\npassword=hidden-demo";
            ClickTest("生成分工单");
            RenderPage(8, path, 1110, 770);
            if (stage != 1 || worker != null || AgentPrompt(false).Contains("hidden-demo")) throw new Exception("Preview");
            RenderPage(8, null, 880, 535);
            EditorNamed("带回的结果").Text = "核实第一项";
            ClickTest("生成复核单");
            RenderPage(8, null, 880, 535);
            if (!AgentPrompt(true).Contains("核实第一项")) throw new Exception("Manual review");
            EditorNamed("带回的结果").Text = "需修订";
            ClickTest("核对两份结果");
            RenderPage(8, null, 880, 535);
            if (stage != 3 || draftTokens != null || reviewTokens != null) throw new Exception("Manual tasks");
            ClickTest("重新开始");
            assignment = "核对三项材料";
            workerPath = typeof(Desk).Assembly.Location;
            stage = 1;
            LocalOnly = false; // Test assembly only, synthetic worker.
            SimulateWorker();
            if (stage != 2 || draftTokens != 50 || draftAnswer != "第一份成稿") throw new Exception("First response");
            SimulateWorker();
            if (stage != 3 || reviewTokens != 50 || !reviewAnswer.Contains("修订稿")) throw new Exception("Review response");
            try { ParseNative("{\"type\":\"turn.failed\"}"); throw new Exception("Failure accepted"); }
            catch (InvalidDataException) {}
            RenderPage(4, null, 880, 535);
            ClickTest("清除本窗口数据，返回首页");
            if (stage != 0 || assignment != "" || draftAnswer != "" || reviewAnswer != "" || notes != "" || logInput != "" || session != null)
                throw new Exception("Workspace reset");
        }
        bool Seen(string name) {
            return Descendants(body).OfType<TextBlock>().Any(text => text.Text.Contains(name));
        }
        void AwaitTick() {
            var until = DateTime.UtcNow.AddSeconds(20);
            while (liveBusy && DateTime.UtcNow < until)
                Dispatcher.Invoke(DispatcherPriority.Background, new Action(() => {}));
            if (liveBusy) throw new Exception("Monitor timeout");
        }
        void VerifyTracking(string path) {
            var root = Path.Combine(Folder, "private", "desktop-check-" + Guid.NewGuid().ToString("N"));
            var folder = Path.Combine(root, "sessions");
            Directory.CreateDirectory(folder);
            var id = "00000000-0000-4000-8000-000000000001";
            var file = Path.Combine(folder, "rollout-2025-01-02T03-04-05-" + id + ".jsonl");
            Environment.SetEnvironmentVariable("CODEX_HOME", root);
            Environment.SetEnvironmentVariable("CODEX_THREAD_ID", id);
            File.WriteAllText(file, "");
            try {
                BeginTracking();
                AwaitTick();
                liveTimer.Stop();
                RenderPage(0, null, 880, 535);
                if (session != null || !Seen("第一条完整记录") || Seen("5,220")) throw new Exception("Waiting " + waiting);
                var serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
                var tokens = new { input_tokens = 800, cached_input_tokens = 600, output_tokens = 50, total_tokens = 850 };
                var rows = new object[] {
                    new { type = "session_meta", payload = new { cwd = @"C:\sample", id } },
                    new { type = "event_msg", payload = new { type = "task_started", turn_id = "demo" } },
                    new { type = "event_msg", payload = new { type = "user_message", message = "整理对照表" } },
                    new { type = "event_msg", payload = new { type = "token_count", info = new { last_token_usage = tokens,
                        total_token_usage = tokens, model_context_window = 1000 } } },
                    new { type = "token_usage_record", payload = new { usage = tokens, thread_token_usage = tokens, response_id = "r1" } }
                };
                File.AppendAllText(file, String.Join("\n", rows.Select(row => serializer.Serialize(row))) + "\n");
                LiveTick();
                AwaitTick();
                budgetText = "700";
                RenderPage(4, null, 1110, 770);
                ClickTest("更新提醒");
                if (!Exceeded || Number(session, "total").HasValue || Number(session, "provisional") != 850)
                    throw new Exception("Live budget");
                RenderPage(0, null, 880, 535);
                if (!Seen("观察值") || !Seen("850") || !Seen("达到会话提醒值") || Seen("5,220")) throw new Exception("Provisional values");
                var done = serializer.Serialize(new { type = "event_msg", payload = new { type = "task_complete", turn_id = "demo",
                    duration_ms = 1300, last_agent_message = "已检查两行\npassword=hidden-demo" } }) + "\n";
                File.AppendAllText(file, done + done);
                LiveTick();
                AwaitTick();
                if (Number(Map(session, "tasks"), "completed") != 1 || sessionKey == null) throw new Exception("Deduplication");
                LiveTick();
                AwaitTick();
                if (Number(session, "total") != 850) throw new Exception("Unchanged poll");
                for (int index = 0; index < 3; index++) {
                    RenderPage(index, null, 1110, 820);
                    if (Seen("5,220") || (index < 2 && !Seen("850")) || (index == 2 && !Seen("已结束 1 轮")))
                        throw new Exception("Wrong session on page " + index);
                }
                ClickTest("暂停并登记产出");
                if (!frozen || tracking || monitor != null) throw new Exception("Freeze");
                RenderPage(2, null, 1110, 770);
                if (!Seen("850")) throw new Exception("Frozen snapshot");
                if (Str(Engine(new { action = "session", path = file }), "matchKey") != sessionKey)
                    throw new Exception("Cross-mode identity");
                budget = null;
                RenderPage(0, null, 1110, 770);
                if (!Seen("考虑压缩后继续") || !Seen("80%")) throw new Exception("Context");
                ClickTest("效率优先");
                if (ModeIndex != 2 || Str(StrategyNow, "decision") != "continue") throw new Exception("Fast mode");
                RenderPage(0, null, 1110, 770);
                ClickTest("节省优先");
                if (ModeIndex != 0 || Str(StrategyNow, "decision") != "compact") throw new Exception("Save mode");
                RenderPage(0, null, 1110, 770);
                ClickTest("智能平衡");
                RenderPage(0, null, 1110, 770);
                ClickTest("仅观察");
                RenderPage(0, null, 1110, 770);
                if (Seen("考虑压缩后继续")) throw new Exception("Observation");
                ClickTest("显示建议");
                RenderPage(3, null, 1110, 770);
                if (!Seen("回本条件") || !Seen("80%")) throw new Exception("Basis");
                BeginTracking();
                AwaitTick();
                if (!tracking || Number(session, "total") != 850) throw new Exception("Resume");
                RenderPage(4, null, 1110, 770);
                ClickTest("清除本窗口数据，返回首页");
                if (tracking || monitor != null || session != null || budget.HasValue || page != 5)
                    throw new Exception("Live reset");
            } finally { StopLive(); }
        }
        static void SynchronizationContextSetup() {
            System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        }
    }
}
#endif
