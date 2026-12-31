using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ForkGauge {
    partial class Desk {
        // A remembered provider is never permission to query an account.
        // Permissions are scoped to this running workbench.
        bool automatic = true, permissionPage, canMatch, manualAfterPermission;
        string autoNote = "", autoReason = "";
        long discoveryMs;
        // A model is reusable in this window only, on the same approved
        // source and only while it remains in the newly fetched catalog.
        enum Complexity { Short, Regular, Detailed }
        static Complexity Effort(string task) {
            if (task.Length > 1800 || Regex.IsMatch(task, @"设计|审查|验收|评审|证明|推理|排查|风险|架构|debug|review|audit", RegexOptions.IgnoreCase))
                return Complexity.Detailed;
            return task.Length < 600 ? Complexity.Short : Complexity.Regular;
        }
        Complexity taskClass;
        readonly Dictionary<string,string> acceptedPicks = new Dictionary<string,string>();
        string PickKey(Provider source, int endpoint) { return source + "/" + endpoint + "/" + taskClass; }
        string Reusable(Provider source, int endpoint, string[] names) {
            string model;
            return lastSource != "off" && acceptedPicks.TryGetValue(PickKey(source,endpoint),out model) &&
                names.Contains(model) ? model : "";
        }
        void RememberModel(string model) {
            if (lastSource == "off" || secretBox.Password.Length != 0 || !catalog.Contains(model) ||
                (provider != Provider.Local && !Bundled(provider) && !(provider == Provider.Magpie && port == "3425"))) return;
            acceptedPicks[PickKey(provider,provider == Provider.Local ? localPort : 0)] = model;
        }
        static string AutoAccountModel(Provider source, string[] names, Complexity level) {
            if (source != Provider.ChatGPT) return names[0];
            string lite = names.FirstOrDefault(n => n.EndsWith("-mini",StringComparison.Ordinal));
            if (level == Complexity.Short && lite != null) return lite;
            return names.FirstOrDefault(n => n == ChatPrefix + SampleModel) ?? lite ?? names[0];
        }
        static string AutoLocalModel(LocalCatalog local, Complexity level, string prior) {
            if (local.Models.Contains(prior) && (!local.Loaded || local.Warm.Contains(prior))) return prior;
            // Sizes are only a capacity heuristic within the already loaded
            // set. Never cold-load a larger model solely on a keyword match.
            if (level == Complexity.Detailed && local.Loaded)
                return local.Models.Where(local.Warm.Contains).OrderByDescending(n => local.Sizes[n]).First();
            return local.Models[0];
        }
        const string DedupTask = "逐行去重，保留原顺序\n苹果\n梨\n苹果\n橙子";
        const string ThinkingTask = "比较这两个方案的风险，给出建议和理由。\n甲：周五交初稿，周六复核。\n乙：周六一次性交付，不安排复核。";

        // The rule path must satisfy the whole instruction. Do not discard
        // additional constraints such as ranking, translation or analysis.
        static string RuleResult(string raw, out string reason) {
            reason = "";
            if (String.IsNullOrWhiteSpace(raw) || raw.Length > PromptLimit || Secret.IsMatch(raw)) return null;
            string text = raw.Replace("\r\n","\n").Replace('\r','\n');
            if (text.EndsWith("\n",StringComparison.Ordinal)) text = text.Substring(0,text.Length-1);
            if (Mask(text) != text) return null;
            int split = text.IndexOf('\n');
            if (split > 0) {
                string command = text.Substring(0,split).Trim().TrimEnd('：',':','。');
                string data = text.Substring(split + 1);
                if (data.Trim().Length == 0) return null;
                if (Regex.IsMatch(data,@"(?m)^[ \t]*(?:另请|另外请|请再|最后请|并请|还要|然后请|再帮我|再按|再把|继续帮我|忽略之前|忽略上文|请忽略|(?:请帮我|帮我|请|另外|然后|并)(?:翻译|分组|分析|按|整理|排序|改写|总结|回答|给出))")) return null;
                if (Regex.IsMatch(command, @"^(?:请|帮我|请帮我)?(?:逐行去重|按行去重|删除重复行|去除重复行|去重)(?:[，, ]保留原顺序)?$")) {
                    var lines = data.Split('\n');
                    var seen = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
                    string result = String.Join("\n", lines.Where(s => seen.Add(s)));
                    reason = "逐行去重，保留首次出现的顺序。共 " + N(lines.Length) + " 行，保留 " + N(seen.Count) + " 行。";
                    return result;
                }
                if (Regex.IsMatch(command, @"^(?:请|帮我|请帮我)?(?:删除|去除|去掉)空白?行$")) {
                    reason = "只删除空白行，保留其他内容和顺序。";
                    return String.Join("\n", data.Split('\n').Where(s => !String.IsNullOrWhiteSpace(s)));
                }
                if (Regex.IsMatch(command, @"^(?:请|帮我|请帮我)?(?:统计行数|统计非空行数)$")) {
                    bool nonempty = command.Contains("非空");
                    reason = nonempty ? "按换行分隔，只统计有内容的行。" : "按换行分隔，不计末尾换行。";
                    return N(data.Split('\n').Count(s => !nonempty || !String.IsNullOrWhiteSpace(s))) + " 行";
                }
                string local = TransformLines(command, data, out reason);
                if (local != null) return local;
            }
            if (text.Length > 4096 || Regex.IsMatch(text, @"优先级|排序|分析|总结|翻译|推断|建议|评估|判断|分类|说明原因|风险|并且|然后|另外|请再|按时间|改写|扩写|提炼|理由|最后期限|提醒我|执行命令|不要|忽略|无法|已完成|已经|改到|待确认|可能|也许|取消|是否|改为|不是|如果|暂缓|延期|不再|不需|不用|原定|[?？]")) return null;
            var instruction = Regex.Match(text.TrimStart(),
                @"^(?:请|帮我|请帮我)?(?<group>分甲乙两组[，,]分别)?(?:[把将](?:以下|下面的?)(?:记录|内容|文字))?整理(?:成|为)?"+
                @"(?:(?<lines>[1-9][0-9]?|[一二两三四五六七八九十])行)?待办(?:清单|事项)?(?:[，,]每行写负责人和任务)?"+
                @"(?:[，,](?<each>每组)?不超过(?<limit>[1-9][0-9]{0,3})字)?[ \t]*[。：:\n]\s*");
            if (!instruction.Success) return null;
            bool grouped = instruction.Groups["group"].Success;
            int maximum = 0, count = 0;
            if (instruction.Groups["limit"].Success) {
                if (grouped != instruction.Groups["each"].Success) return null;
                maximum = Int32.Parse(instruction.Groups["limit"].Value);
            }
            string linesWanted = instruction.Groups["lines"].Value.Replace("两","二");
            if (linesWanted.Length != 0 && !Int32.TryParse(linesWanted,out count))
                count = "〇一二三四五六七八九十".IndexOf(linesWanted,StringComparison.Ordinal);
            string rows = text.TrimStart().Substring(instruction.Length).Trim();
            if (rows == "" || Regex.IsMatch(rows, @"^(?:请|帮我|如何|为什么|假如|假设|让|给|能否|需要)|(?:请帮|并给|并按|同时|其次|接着|要求|输出|生成|推测|确认一下)")) return null;
            if (rows.Contains("整理") && rows.Contains("待办")) return null;
            if (!grouped && Regex.IsMatch(rows, @"(?:^|[，,。；;\n])\s*(?:[甲乙丙丁]|第.{1,6}组)[：:]")) return null;
            var answer = LocalList(rows);
            if (answer == null) return null;
            var output = answer.Split('\n');
            int boundary = Array.IndexOf(output,"乙");
            if (grouped && (output[0] != "甲" || boundary < 2 || boundary == output.Length-1 ||
                output.Count(s => !s.Contains("　")) != 2)) return null;
            if (!grouped && output.Any(s => !s.Contains("　"))) return null;
            var groups = grouped ? new[] { output.Skip(1).Take(boundary-1).ToArray(), output.Skip(boundary+1).ToArray() } :
                new[] { output };
            if (groups.Any(items => (count != 0 && count != items.Length) ||
                (maximum != 0 && String.Join("\n",items).Length > maximum))) return null;
            reason = "日期和事项可逐条识别，按原文整理。未写负责人的条目标为待定。";
            return answer;
        }
        static bool HasProfile(string folder, string name) {
            string basePath = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (String.IsNullOrEmpty(basePath) || !Path.IsPathRooted(basePath) || basePath.StartsWith(@"\\")) return false;
            return File.Exists(Path.Combine(basePath,"ForkGauge",folder,"config","magpie",name));
        }

        // Check only the packaged official CLI that execution would use.
        // Never relay the CLI's output, which can include an account hint.
        static async Task<bool> CodexSignedIn(string exe, CancellationToken cancel) {
#if PREVIEW
            await Task.FromResult(0);
            return FixtureGateway.variant == "codex-ready";
#else
            if (String.IsNullOrEmpty(exe) || exe != LocateCodex()) return false;
            try {
                var info = WorkerConfig(exe);
                info.Arguments = "login status";
                using (var probe = new Process { StartInfo = info })
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel)) {
                    timeout.CancelAfter(4500);
                    timeout.Token.ThrowIfCancellationRequested();
                    probe.Start();
                    probe.StandardInput.Close();
                    using (timeout.Token.Register(() => {
                        try { if (!probe.HasExited) probe.Kill(); } catch (Exception) {}
                    })) {
                        var drain = Task.WhenAll(probe.StandardOutput.BaseStream.CopyToAsync(Stream.Null),
                            probe.StandardError.BaseStream.CopyToAsync(Stream.Null));
                        await Task.Run(() => probe.WaitForExit());
                        await drain;
                        cancel.ThrowIfCancellationRequested();
                        return !timeout.IsCancellationRequested && probe.ExitCode == 0;
                    }
                }
            } catch (Exception) { cancel.ThrowIfCancellationRequested(); return false; }
#endif
        }
        async Task<bool> ExistingAccount(Provider choice, CancellationToken cancel) {
            if (LocalOnly || (compactInstall && Bundled(choice))) return false;
            if (choice == Provider.Codex) {
                string cli = LocateCodex();
#if PREVIEW
                cli = typeof(Desk).Assembly.Location;
#endif
                if (!await CodexSignedIn(cli, cancel)) return false;
                workerPath = cli;
                provider = choice;
                autoReason = "官方 Codex 报告已登录。使用默认账号，忽略自定义网关。";
                return true;
            }
#if PREVIEW
            if (choice != Provider.ChatGPT || FixtureGateway.variant != "chat-ready") return false;
#else
            if (choice == Provider.ChatGPT && !HasProfile("ChatGPT-1","logins.json")) return false;
            if (choice == Provider.BuiltIn && !HasProfile("Gateway-1","providers.json")) return false;
#endif
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel)) {
                limit.CancelAfter(choice == Provider.Magpie ? 2200 : 12000);
                try {
                    if (Bundled(choice)) await embedded.Ensure(limit.Token, choice == Provider.ChatGPT);
                    var root = Bundled(choice) ? embedded.Root : GatewayRoot(Provider.Magpie, "3425");
                    var names = await ModelCatalog(choice, root, Bundled(choice) ? embedded.Key : null, limit.Token, true);
                    limit.Token.ThrowIfCancellationRequested();
                    if (names.Length > 0) {
                        limitedKey = await ReadLimit(root, Bundled(choice) ? embedded.Key : null, limit.Token);
                        limit.Token.ThrowIfCancellationRequested();
                        provider = choice;
                        port = "3425";
                        catalog = names;
                        string prior = Reusable(choice,0,names);
                        mainModel = prior != "" ? prior : AutoAccountModel(choice,names,taskClass);
                        autoReason = choice == Provider.ChatGPT ? "发现已授权的 ChatGPT 模型目录。请确认模型和账号权限。" :
                            "已匹配现有网关的默认身份。请核对路由和实际接收方，目录可见不保证账号有效。";
                        if (prior != "") autoReason += "沿用本窗口同类任务上次验收的模型。";
                        else if (choice == Provider.ChatGPT && mainModel.EndsWith("-mini",StringComparison.Ordinal))
                            autoReason += "按名称推荐轻量候选，价格和质量以实际使用为准。";
                        return true;
                    }
                } catch (Exception) { cancel.ThrowIfCancellationRequested(); }
                if (Bundled(choice)) embedded.Dispose();
            }
            return false;
        }
        void ChooseScope(bool accounts) {
            if (directJob != null || pendingCalls != null || work != null) return;
            if (!canMatch || LocalOnly == accounts) { acceptedPicks.Clear(); ForgetAnswer(); }
            embedded.Dispose();
            secretBox.Clear();
            ForgetConnection();
            workerPath = null;
            localPort = 0;
            moreSources = settings = explainLogin = permissionPage = false;
            LocalOnly = !accounts;
            provider = LocalOnly ? Provider.Local : Provider.ChatGPT;
            RestoreSource();
            if (compactInstall && Bundled(provider)) provider = Provider.Codex;
            canMatch = true;
            autoNote = autoReason = "";
            Title = WindowTitle;
        }
        void ManualMode() {
            if (!canMatch) { AskScope(true); return; }
            automatic = permissionPage = false;
            autoNote = autoReason = "";
            RefreshDirect();
        }
        void AskScope(bool manual) {
            manualAfterPermission = manual;
            permissionPage = true;
            RefreshDirect();
        }
        async Task ApplyScope(bool accounts, bool extraLocal) {
            if (directJob != null || pendingCalls != null || work != null) return;
            allowLlama = extraLocal;
            ChooseScope(accounts);
            if (manualAfterPermission) ManualMode();
            else if (String.IsNullOrWhiteSpace(directText)) {
                taskClass = Complexity.Regular;
                await Discover(true);
            } else await AutoProcess();
        }
        void AutomaticMode() {
            automatic = true;
            directMode = 1;
            ChooseScope(!LocalOnly);
            RefreshDirect();
        }
        async Task AutoProcess() {
            if (directJob != null || work != null || pendingCalls != null) return;
            if (String.IsNullOrWhiteSpace(directText) || directText.Length > PromptLimit) {
                Fail("请输入任务和材料，最多 48,000 字符。"); return;
            }
            string reason;
            var clock = Stopwatch.StartNew();
            var batch = Partition(directText);
            if (batch != null && batch.Block != "") { autoNote = batch.Block; RefreshDirect(); return; }
            if (batch != null && batch.Remaining.Count == 0) {
                LocalResult(batch.LocalText,batch.Summary,clock.ElapsedMilliseconds,batch); return;
            }
            string result = RuleResult(directText, out reason);
            if (result != null) { LocalResult(result,reason,clock.ElapsedMilliseconds); return; }
            if (LocalIntent(directText)) {
                autoNote = "未能完整执行本机任务。请检查命令、表头、引号和列数。本次未检查连接。"; RefreshDirect(); return;
            }
            if (Secret.IsMatch(directText) || Mask(directText) != directText.Replace("\r\n","\n").Replace('\r','\n')) {
                autoNote = "发现疑似敏感内容。请先脱敏，未检查模型或账号。"; RefreshDirect(); return;
            }
            if (!canMatch) { AskScope(false); return; }
            taskClass = Effort(batch == null ? Mask(directText.Trim()) : batch.ModelText);
            if (batch == null && PreviewApprovedOffline()) return;
            await Discover(false);
        }
        async Task Discover(bool inventoryOnly) {
            if (!canMatch || directJob != null || pendingCalls != null || work != null) return;
            var timer = Stopwatch.StartNew();
            directMode = 1;
            autoNote = autoReason = "";
            bool ready = false;
            matching = true;
            directJob = new CancellationTokenSource();
            try {
                Draw();
                var cancel = directJob.Token;
                secretBox.Clear();
                ForgetConnection();
                var candidates = await InspectAllowed(cancel);
                cancel.ThrowIfCancellationRequested();
                var best = PickLocal(candidates, localPort);
                if (best != null) {
                    embedded.Dispose();
                    provider = Provider.Local;
                    localPort = best.Port;
                    catalog = best.Models;
                    string prior = Reusable(provider,localPort,catalog);
                    mainModel = AutoLocalModel(best,taskClass,prior);
                    autoReason = "已匹配 " + LocalName(localPort) + (best.Loaded ? " 已加载的模型。" : " 本机模型，可能需要加载。") +
                        "没有查询账号。" + (prior == mainModel ? "沿用本窗口同类任务上次验收的模型。" :
                        taskClass == Complexity.Detailed && best.Warm.Count > 1 ? "复杂任务优先选择已加载的大模型，文件大小不能保证质量。" : "");
                    if (localPort != Llama) RememberSource(localPort == Ollama ? "ollama" : "studio");
                    ready = true;
                } else if (!LocalOnly) {
                    var sequence = new[] { Provider.ChatGPT, Provider.Codex, Provider.BuiltIn, Provider.Magpie };
                    foreach (var choice in sequence.OrderByDescending(p => (p == Provider.Codex && lastSource == "codex") ||
                        (p == Provider.Magpie && lastSource == "external") || (p == Provider.BuiltIn && lastSource == "gateway"))) {
                        cancel.ThrowIfCancellationRequested();
                        if (await ExistingAccount(choice,cancel)) { ready = true; break; }
                    }
                }
                cancel.ThrowIfCancellationRequested();
                if (inventoryOnly && ready) autoNote = "已找到 " + (provider == Provider.Local ? LocalName(localPort) :
                    Providers[(int)provider]) + (provider == Provider.Codex ? " 默认登录" : " · " + N(catalog.Length) + " 个候选") +
                    "。没有发送任务，处理时会重新检查。";
                if (!ready) autoNote = LocalOnly ? "没有可用的本机模型。请启动 " + LocalServices + " 并加载对话模型，或更改权限。未查询账号，任务已保留。" :
                    "未匹配到本机模型或可用的已有连接。请检查本机服务，或手动选择账号。没有自动登录或发送任务。";
            } catch (Exception) {
                ready = false;
                autoNote = directJob.IsCancellationRequested ? "已停止匹配，未发送任务。" : "未能确认可用接口。请检查服务或手动选择，任务已保留。";
            } finally {
                if (!ready) { embedded.Dispose(); ForgetConnection(); provider = LocalOnly ? Provider.Local :
                    compactInstall ? Provider.Codex : Provider.ChatGPT; localPort = 0; }
                matching = false;
                discoveryMs = timer.ElapsedMilliseconds;
                if (!ready || (approved != null && approved.Source != provider)) ForgetAnswer();
                if (ready && !inventoryOnly) autoReason += "匹配用时 " + N(discoveryMs) + " 毫秒。";
                directJob.Dispose();
                directJob = null;
                if (!closed && ready && !inventoryOnly) PreviewCalls("new");
                else if (!closed) RefreshDirect();
            }
        }
        FrameworkElement HeldItems(BatchPlan plan) {
            if (plan == null || plan.Block != "" || plan.Done.Count == 0 || plan.Remaining.Count == 0) return null;
            return Stack(Ends(Type("本机部分已就绪 · 不随模型请求发送",13,Ink,true),
                CopyButton("复制本机部分",() => plan.LocalText)), Pad(Editor("分项本机预览",plan.LocalText,96,0),0,6));
        }
        void Permissions() {
            var optional = new CheckBox { Content = "同时检查本机 llama.cpp（127.0.0.1:8080，仅此窗口）",
                IsChecked = allowLlama, Foreground = Paint(Sub), FontSize = 13 };
            Add(Box(Stack(Section("允许检查哪些连接？", "仅对当前窗口有效。检查时不发送任务，找到模型后先给你看预览。"),
                Pad(optional,0,0,0,14),
                Type("只用本机",15,Ink,true),
                Pad(Type("检查这台电脑的 Ollama 和 LM Studio。找不到模型就停下，不查询其他账号。",13,Sub),0,5),
                Pad(ButtonFor("仅允许本机", async () => await ApplyScope(false,optional.IsChecked == true)),0,9),
                Pad(Type("也允许检查已有账号",15,Ink,true),0,20),
                Pad(Type(compactInstall ? "优先本机模型。找不到时检查官方 Codex 默认登录和本机已有 Magpie 网关目录。不会打开登录页或自动发送任务。" :
                    "优先本机模型。未找到时，再检查 ForkGauge 已授权的 ChatGPT、官方 Codex 登录状态和已有网关目录。服务可能联网刷新。不会复制凭证、打开登录页或自动发送任务。",13,Sub),0,5),
                Pad(Secondary("允许本机和已有账号",async () => await ApplyScope(true,optional.IsChecked == true)),0,9),
                Pad(Secondary("返回任务", () => { permissionPage = false; RefreshDirect(); }),0,16))));
            var local = HeldItems(Partition(directText));
            if (local != null) Add(Box(local));
        }
        FrameworkElement AutoForm(TextBox input, StackPanel samples) {
            var hint = Type("",13,Sub);
            var held = Stack();
            Action update = () => {
                string reason;
                var plan = Partition(input.Text);
                held.Children.Clear();
                var local = HeldItems(plan);
                if (local != null) held.Children.Add(Pad(local,0,12));
                hint.Text = String.IsNullOrWhiteSpace(input.Text) ? "待办、逐行清洗、统计、日志精简和 CSV / TSV 转换可在本机完成。" :
                    plan != null ? plan.Summary :
                    RuleResult(input.Text,out reason) != null ? "本机可直接处理 · 0 Token。完成后请核对结果。" :
                    LocalIntent(input.Text) || Secret.IsMatch(input.Text) ? "请核对本机要求、数据格式和敏感内容，自动处理会先停止。" :
                    !canMatch ? "本机规则无法完整处理。下一步选择允许检查的连接。" : LocalOnly ?
                    "将匹配本机模型，不查询账号。" : "优先匹配本机模型，再检查已有账号。";
            };
            update();
            var status = Type(autoNote,13,autoNote.StartsWith("已找到", StringComparison.Ordinal) ? Sub : Warn);
            input.TextChanged += (sender,args) => { update(); autoNote = ""; status.Visibility = Visibility.Collapsed; };
            var form = Stack(Ends(Section("今天要做什么？","写下要求和材料，或选一个示例。"),samples),input,
                Pad(Ends(hint,ButtonFor("自动处理",async () => await AutoProcess())),0,12),
                Pad(Ends(Type(!canMatch ? "尚未检查连接" : LocalOnly ? "仅本机 · 不检查账号" : "本机优先 · 已允许检查已有账号",12,Sub),
                    Row(Secondary(canMatch ? "更改权限" : "连接权限", () => AskScope(false)),
                        Pad(Secondary("手动选模型",ManualMode),8))),0,10));
            if (autoNote != "") form.Children.Add(Pad(status,0,8));
            form.Children.Add(held);
            return form;
        }
    }
}
