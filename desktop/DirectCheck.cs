#if PREVIEW
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Controls;
using System.Windows.Threading;
using Data = System.Collections.Generic.Dictionary<string,object>;

namespace ForkGauge {
    partial class Desk {
        sealed class FixtureGateway : HttpMessageHandler {
            public static string variant = "";
            public static readonly List<string> requests = new List<string>();
            public static readonly List<string> routes = new List<string>();
            public static readonly HashSet<string> sessions = new HashSet<string>();
            public static int active, peak, connections;
            public static TaskCompletionSource<bool> pair;
            public static bool unsafeRequest;
            static HttpResponseMessage Reply(object value, int code = 200) {
                return new HttpResponseMessage((HttpStatusCode)code) {
                    Content = new StringContent(new JavaScriptSerializer().Serialize(value))
                };
            }
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken cancel) {
                var target = message.RequestUri.AbsolutePath;
                bool local = message.RequestUri.Port == 3425;
                string auth = message.Headers.Authorization == null ? "" : message.Headers.Authorization.Parameter;
                if (variant.StartsWith("llama") && message.RequestUri.Port == Llama) {
                    connections++;
                    if (!allowLlama || message.Method != HttpMethod.Get || message.RequestUri.Host != "127.0.0.1" ||
                        auth != "" || message.Content != null || message.Headers.Contains("X-Magpie-Session")) unsafeRequest = true;
                    if (target == "/props") return Reply(new { model_alias = "local.gguf", model_path = "models/local.gguf",
                        default_generation_settings = new {}, total_slots = 1, build_info = "fixture", chat_template = "test",
                        is_sleeping = variant == "llama-sleep" });
                    if (target == "/v1/models") return Reply(new { data = new[] {new {id = "local.gguf", @object = "model",
                        owned_by = variant == "llama" ? "llamacpp" : "proxy", meta = new {n_params=9999999, n_ctx=4096, size=8000000} }} });
                    unsafeRequest = true;
                    throw new Exception("Unexpected llama.cpp endpoint");
                }
                if ((variant == "local" || variant == "empty" || variant == "chat-ready" || variant == "codex-ready" ||
                    variant.StartsWith("warm") || variant.StartsWith("llama")) &&
                    (message.RequestUri.Port == Ollama || message.RequestUri.Port == Studio)) {
                    connections++;
                    if (message.Method != HttpMethod.Get || message.RequestUri.Host != "127.0.0.1" ||
                        auth != "" || message.Content != null || message.Headers.Contains("X-Magpie-Session"))
                        unsafeRequest = true;
                    if (variant.StartsWith("warm") && message.RequestUri.Port == Ollama) {
                        if (target == "/api/tags") return Reply(new { models = new[] {
                            new { name = "small", size = 2000000, details = new {format = "gguf"}, digest = "small-hash" },
                            new { name = "large", size = 9000000, details = new {format = "gguf"}, digest = "large-hash" }
                        } });
                        if (target == "/api/ps") return variant == "warm-404" ? Reply(new {},404) :
                            Reply(new { models = new[] {new {name = "large", digest = variant == "warm" ? "large-hash" : "stale"},
                                new {name = "unknown", digest = "hash"} } });
                        if (target == "/v1/models") return Reply(new { data = new[] { new {id = "small"}, new {id = "large"}, new {id = "unknown"} } });
                    }
                    if (target == "/api/tags" && message.RequestUri.Port == Ollama)
                        return Reply(new { models = new object[] { new { name = "demo:latest", size = 3000000,
                            details = new {format = "gguf"}, remote_host = variant != "local" ? "https://example.invalid" : "" } } });
                    if (target == "/v1/models" && message.RequestUri.Port == Ollama)
                        return Reply(new { data = new[] { new {id = "demo:latest"} } });
                    if (target == "/api/v1/models" && message.RequestUri.Port == Studio)
                        return Reply(new {error = "redirect"}, 307);
                    unsafeRequest = true;
                    throw new Exception("Unexpected discovery target");
                }
                if (local && auth != "" || !local && auth != "fixture-only") unsafeRequest = true;
                if (message.Method == HttpMethod.Get) {
                    connections++;
                    if (message.Content != null || message.Headers.Contains("X-Magpie-Session")) unsafeRequest = true;
                    if (target == "/api/hello") return Reply(new { name = variant == "wrong" ? "other" : "magpie" });
                    if (target == "/v1/magpie/limit" && variant == "own-text-unknown") return Reply(new {},404);
                    if (target == "/v1/magpie/limit") return Reply(new { limited = !variant.StartsWith("own-text") || variant == "own-text-limit" });
                    if (target == "/v1/models" && (variant == "chat" || variant == "chat-ready" || variant == "own-text" || variant == "own-text-limit" || variant == "shared-ok")) return Reply(new { data = new object[] {
                        new { id = "group/route" }, new { id = "chatgpt-api/gpt-5.6-luna" }, new { id = "chatgpt-api/test-mini" },
                        new { id = "codex/gpt-5.6-luna" }, new { id = "chatgpt-api/other/invalid" } } });
                    if (target == "/v1/models") return Reply(new { data = new object[] {
                        new { id = "simple/mini" }, new { id = "simple/pro" }, new { id = "group/route" },
                        new { id = "other", kind = "image" }, new { id = "simple/mini" } } });
                    throw new Exception("Unknown catalog request");
                }
                if (target != "/v1/chat/completions" || message.Method != HttpMethod.Post) throw new Exception("Chat endpoint");
                if (local != message.Headers.Contains("X-Magpie-Session")) unsafeRequest = true;
                if (local && !sessions.Add(message.Headers.GetValues("X-Magpie-Session").Single())) unsafeRequest = true;
                var json = await message.Content.ReadAsStringAsync();
                var body = new JavaScriptSerializer().Deserialize<Data>(json);
                string prompt = Str(Rows(body, "messages").Single(), "content");
                if (body.Count != 3 || Flag(body, "stream") || !ValidModel(Str(body, "model")) ||
                    json.Contains("fixture-only") || json.Contains("masked-demo")) unsafeRequest = true;
                var barrier = pair;
                lock (requests) {
                    requests.Add(prompt);
                    routes.Add(Str(body,"model"));
                    active++;
                    peak = Math.Max(active, peak);
                    if (barrier != null && active == 2) barrier.TrySetResult(true);
                }
                try {
                    // Wait for both independent submissions, not a race against
                    // a short synthetic response on a loaded desktop.
                    if (barrier != null && await Task.WhenAny(barrier.Task, Task.Delay(3000, cancel)) != barrier.Task)
                        throw new Exception("Second submission did not arrive");
                    await Task.Delay(variant == "wait" ? 10000 : 12, cancel);
                    if (variant == "limit") return Reply(new { error = new { type = "gateway_key_limit" } }, 429);
                    if (variant == "redirect") return Reply(new {}, 307);
                    if (variant == "unauthorized") return Reply(new { error = "do not show this" }, 401);
                    var text = prompt.EndsWith(FixedTranslation,StringComparison.Ordinal) ? "A07 于 UTC 15:30 发货。" :
                        variant == "shared-ok" ? "第 2 项\n甲一\n第 3 项\n乙二" :
                        prompt.Contains("待核查初稿") ? "复核完成，补充负责人。" : prompt.Contains("修订要求") ? "按要求修改完成。" : "已整理三条待办。";
                    return Reply(new {
                        model = variant == "chat" || variant == "own-text" ? "gpt-5.6-luna" : "fixture/reported",
                        choices = new[] { new { finish_reason = variant == "incomplete" ? "length" : "stop",
                            message = new { role = "assistant", content = text } } },
                        usage = variant == "missing" ? null : new { prompt_tokens = variant == "chat" ? 82 : 42, completion_tokens = 18,
                            total_tokens = variant == "conflict" ? 59 : variant == "chat" ? 100 : 60, prompt_tokens_details = new { cached_tokens = 17 } }
                    });
                } finally { lock (requests) { active--; } }
            }
        }
        void DirectRender(string path = null, string name = null) {
            string folder = path == null || name == null ? null : Path.Combine(path, name);
            if (folder != null) Directory.CreateDirectory(folder);
            RenderPage(5, folder, 1110, 770);
            RenderPage(5, null, 880, 535);
        }
        ComboBox ModelField() {
            return Descendants(body).OfType<ComboBox>().Single(item =>
                System.Windows.Automation.AutomationProperties.GetName(item) == "使用模型");
        }
        void VerifyConnectionEditing() {
            var measured = Meter("示例", "", new Data {
                {"prompt_tokens", 3800}, {"completion_tokens", 100}, {"total_tokens", 3900},
                {"prompt_tokens_details", new Data {{"cached_tokens", 3300}}},
                {"completion_tokens_details", new Data {{"reasoning_tokens", 10}}}
            }, false);
            if (measured.FreshInput != 500 || measured.Reasoning != 10 || measured.Tokens != 3900 ||
                !UsageParts(new[] { new Call { Answer = measured } }).Contains("未缓存输入 500"))
                throw new Exception("Cached or reasoning tokens counted twice");
            foreach (var extra in new[] { "magpie_estimated", "magpie_deferred", "magpie_cache_unknown", "absent" }) {
                var usage = new Data {{"prompt_tokens", 50}, {"completion_tokens", 3}};
                if (extra == "magpie_cache_unknown") {
                    usage[extra] = true;
                    usage["prompt_tokens_details"] = new Data {{"cached_tokens", 0}};
                } else if (extra != "absent") usage[extra] = new Data {{"prompt_tokens", 10}};
                var parsed = Meter("回复", "", usage, false);
                if (parsed.FreshInput.HasValue || parsed.Tokens.HasValue != (extra == "absent" || extra == "magpie_cache_unknown"))
                    throw new Exception("Missing usage marker: " + extra);
            }
            DirectRender();
            ClickTest("更多接入方式");
            DirectRender();
            ClickTest("内置网关");
            DirectRender();
            ClickTest("填入待办示例");
            ClickTest("连接并预览");
            DirectRender();
            if (FixtureGateway.requests.Count != 0 || pendingCalls.Single().Model != "group/route" ||
                !pendingCalls.Single().Prompt.Contains(SampleTask)) throw new Exception("First preview");
            ClickTest("返回修改");
            DirectRender();
            ClickTest("效率优先");
            DirectRender();
            EditorNamed("直接输入任务").Text = "第一项\n\n第二项";
            requestLimit = "1";
            PreviewCalls("new");
            if (pendingCalls != null || FixtureGateway.requests.Count != 0 || feedback == null || !feedback.Contains("超过上限"))
                throw new Exception("Parallel quota not enforced");
            requestLimit = "";
            DirectRender();
            ClickTest("预览任务");
            DirectRender();
            ClickTest("合并后重新预览");
            if (pendingCalls.Count != 1 || !pendingCalls[0].Prompt.Contains("第一项\n\n第二项") ||
                !pendingCalls[0].Prompt.StartsWith(Instruction(0), StringComparison.Ordinal) ||
                FixtureGateway.requests.Count != 0 || directMode != 0) throw new Exception("Combined preview sent or lost content");
            DirectRender();
            ClickTest("返回修改");
            DirectRender();
            EditorNamed("直接输入任务").Text = "";
            ClickTest("填入合并示例");
            ClickTest("预览任务");
            if (pendingCalls.Single().Prompt != "仅整理文字，不调用工具，不虚构。\n\n" + CombinedSample)
                throw new Exception("Combined example");
            CancelPreview();
            directText = SampleTask;
            PreviewCalls("new");
            if (pendingCalls.Single().Prompt.Length != 70 || !pendingCalls.Single().Prompt.EndsWith(SampleTask))
                throw new Exception("Single example prompt");
            CancelPreview();
            DirectRender();
            ClickTest("外部 Magpie");
            DirectRender();
            ClickTest("连接 Magpie");
            DirectRender();
            ClickTest("连接设置");
            DirectRender();
            if (Descendants(body).OfType<ComboBox>().Count() != 3) throw new Exception("Missing role choices");
            secretBox.Password = "fixture-only";
            surface.UpdateLayout();
            if (mainModel != "" || catalog.Length != 0 || Descendants(body).OfType<ComboBox>().Any() ||
                !Seen("密钥已更换")) throw new Exception("Stale key choices");
            EditorNamed("端口").Text = "3426";
            if (secretBox.Password.Length != 0 || directText != SampleTask) throw new Exception("Endpoint reset");
            ResetManualTest();
            DirectRender();
        }
        void ResetManualTest() {
            string remembered = lastSource;
            ClearWork();
            lastSource = "";
            ChooseScope(true);
            automatic = false;
            lastSource = remembered;
        }
        static void CheckLocalText() {
            string note;
            var cases = new Dictionary<string,string> {
                { "去除每行首尾空白，再删除空行并去重\n A \n \nB\nA", "A\nB" },
                { "去除每行首尾空格\n  A \t \n B", "A \t\nB" },
                { "删除空行并逐行去重并添加行号\nA\nB\n\nA", "1. A\n2. B" },
                { "反转行序\nA\nB\nC\n", "C\nB\nA" },
                { "按字符编码升序排序\nb\nA\na", "A\na\nb" },
                { "去重然后统计行数\nA\nA\nB\n", "2 行" },
                { "按行统计频次\nA\nA\nB\na", "2\tA\n1\tB\n1\ta" },
                { "提取重复行\nA\nB\nB\nA\nB", "A\nB" },
                { "提取错误和警告行\nok 1 - failed sample\n# fail 0\nError A\n完成\n警告 B", "Error A\n警告 B" },
                { "CSV 转 Markdown 表格\n姓名,备注\n小林,\"A,B\"\n小张,\"a|b\nc\"", "| 姓名 | 备注 |\n| --- | --- |\n| 小林 | A,B |\n| 小张 | a\\|b<br>c |" },
                { "TSV提取列：编号\r\n姓名\t编号\r\n小李\t001\r\n小刘\t007\r\n", "001\n007" },
                { "请CSV转换为JSON数组\n编号,备注\n001,\"答\"\"复\"\n002,", "[{\"编号\":\"001\",\"备注\":\"答\\\"复\"},{\"编号\":\"002\",\"备注\":\"\"}]" }
            };
            foreach (var item in cases) {
                string value = RuleResult(item.Key,out note);
                if (value != item.Value || note == "") throw new Exception("Incorrect text rule: " + item.Key.Split('\n')[0] + " => " + value);
            }
            var negative = new[] { "去重后按优先级排序\nA\nA", "去重\nA\n请再翻译", "去重并改写\nA\nA",
                "统计行数并去重\nA\nA", "提取重复行\nA\nB", "去重并按行统计频次\npassword=fixture",
                "CSV转JSON\na,a\nx,y", "CSV转JSON\na,b\n1,2,3", "CSV转Markdown表格\na,b\n\"x,y",
                "CSV提取列：无\n姓名,编号\n小李,007", "CSV提取列：编号\n姓名,编号\n小李,",
                "CSV转JSON\na,b\n1,2\n\n2,3", "CSV转JSON并总结\na,b\n1,2", "提取错误和警告行\nok 1 - failed sample" };
            foreach (string item in negative)
                if (RuleResult(item,out note) != null) throw new Exception("Partial transformation: " + item.Split('\n')[0]);
            foreach (string sampleText in new[] { SampleTask, SampleTaskB, CombinedSample.Replace("\n","\r\n") }) {
                var sampleWork = new Work { Local=true, Task=sampleText, Result=RuleResult(sampleText,out note) };
                if (SampleComparison(sampleWork) != "") throw new Exception("Premature comparison");
                sampleWork.Accepted = true;
                if (!SampleComparison(sampleWork).Contains(sampleText == SampleTask ? "3,740" :
                    sampleText == SampleTaskB ? "3,720" : "3,800")) throw new Exception("Offline receipt");
                sampleWork.Result += "额外文字";
                if (SampleComparison(sampleWork) != "") throw new Exception("Changed local answer matched receipt");
            }
            Console.WriteLine("Offline text: {0} exact outputs and {1} negative cases OK",cases.Count,negative.Length);
        }
        void VerifyBatch(string path) {
            ClearWork();
            var expected = new[] {3,4};
            if (!CoversItems(expected,"第 3 项：甲\n**第4项**乙") ||
                CoversItems(expected,"第 3 项：甲\n第 3 项：乙") || CoversItems(expected,"第 4 项：乙"))
                throw new Exception("Shared answer coverage");
            foreach (string blocked in new[] {"CSV转JSON\na,b\n1", "仅本机：请生成摘要", "统计行数\npassword=fixture"}) {
                directText = blocked;
                DirectRender();
                ClickTest("自动处理");
                if (FixtureGateway.connections != 0 || permissionPage || pendingCalls != null || work != null ||
                    autoNote == "") throw new Exception("Local-only input fell through to discovery");
            }
            var meter = new Call { Model = "codex/" + SampleModel };
            CountBodies(new List<Call> { meter }, new[] { ShortIntro + "\n\n" + SampleTask });
            if (meter.BodyTokens != 49 || InputDifference(meter).Contains("相差")) throw new Exception("Offline meter");
            meter.Answer = new ModelAnswer { Model = SampleModel, Input = 3649, Tokens = 3740, Cached = 3300, Output = 91 };
            if (!InputDifference(meter).Contains("3,600")) throw new Exception("Synthetic overhead");
            meter.Answer.Model = "unmatched";
            if (InputDifference(meter).Contains("相差")) throw new Exception("Model mismatch");
            ChooseScope(true);
            provider = Provider.Magpie;
            mainModel = meter.Model;
            catalog = new[] { mainModel, ChatPrefix + SampleModel };
            directText = ThinkingTask;
            PreviewCalls("new");
            var deadline = DateTime.UtcNow.AddSeconds(6);
            while (!pendingCalls[0].BodyTokens.HasValue && DateTime.UtcNow < deadline)
                Dispatcher.Invoke(DispatcherPriority.Background, new Action(() => {}));
            if (!(pendingCalls[0].BodyTokens < pendingCalls[0].OriginalTokens)) throw new Exception("Preview metering");
            DirectRender(path,"codex-route");
            string wire = pendingCalls[0].Prompt;
            ClickTest("改用同名文本通道预览");
            DirectRender(path,"text-route");
            if (pendingCalls[0].Model != ChatPrefix + SampleModel || pendingCalls[0].Prompt != wire ||
                FixtureGateway.requests.Count != 0 || mainModel != meter.Model) throw new Exception("Alternate route");
            ClickTest("恢复 Codex 预览");
            if (pendingCalls[0].Model != meter.Model || pendingCalls[0].Prompt != wire) throw new Exception("Revert route");
            if (TextAlternative(new Call {Model="group/abc"}) != null) throw new Exception("Group replaced");
            catalog = new[] { mainModel, ChatPrefix + "other" };
            if (TextAlternative(meter) != null) throw new Exception("Different model substituted");
            CancelPreview();
            ClearWork();
            Console.WriteLine("Meter: 49 estimated, synthetic gap 3600, stale model ignored, same-endpoint switch and undo before POST OK");
            var all = "独立任务\n去重\n临时甲\n临时甲\n---\n统计行数\nx\ny";
            foreach (string bad in new[] { "独立任务\n去重\nabc", all + "\n---\n请依据上一项来分析",
                all + "\n---\n", all + "\n---\n总结\npassword=fixture", all + "\n---\n仅本机：分析",
                all + "\n---\n分析\n---\n解释\n---\n撰写", all + "\n---\nCSV 转 JSON\na,b\n1" })
                if (Partition(bad).Block == "") throw new Exception("Ambiguous batch");
            directText = all;
            DirectRender();
            ClickTest("自动处理");
            if (!work.Local || work.Total != 0 || work.LocalItems != 2 || !work.Result.Contains("2 行") ||
                FixtureGateway.connections != 0) throw new Exception("Local batch");
            NewDirect();
            DirectRender();
            ClickTest("分项示例");
            ClickTest("自动处理");
            DirectRender();
            if (!EditorNamed("分项本机预览").Text.Contains("已交") || FixtureGateway.connections != 0)
                throw new Exception("Local portion should be usable before discovery");
            FixtureGateway.variant = "chat-ready";
            ClickTest("允许本机和已有账号");
            DirectRender(path,"batch-preview");
            if (pendingBatch.Done.Count != 2 || !pendingCalls.Single().Prompt.EndsWith(ThinkingTask) ||
                pendingCalls[0].Prompt.Contains("已交") || pendingCalls[0].Prompt.Contains("设计") ||
                FixtureGateway.requests.Count != 0) throw new Exception("Batch preview");
            ClickTest("确认发送一次");
            DirectRender(path,"batch-answer");
            if (work.Total != 60 || work.LocalItems != 2 || work.ModelItems != 1 || !work.Result.Contains("已交") ||
                !work.Result.Contains("已整理三条待办")) throw new Exception("Batch assembly");
            revision = "换一种表述";
            PreviewCalls("revise");
            if (pendingCalls[0].Prompt.Contains("已交") || pendingCalls[0].Prompt.Contains("设计") ||
                !pendingCalls[0].Prompt.Contains(ThinkingTask)) throw new Exception("Batch follow-up leaked local text");
            CancelPreview();
            PreviewCalls("review");
            if (pendingCalls[0].Prompt.Contains("已交") || pendingCalls[0].Prompt.Contains("设计"))
                throw new Exception("Review leaked local text");
            CancelPreview();
            string pair = all + "\n---\n翻译 first-item\n---\n修改 second-item";
            if (acceptedPicks.Count != 0) throw new Exception("No model preference before acceptance");
            DirectRender();
            ClickTest("验收通过");
            if (acceptedPicks.Count != 1 || Reusable(Provider.ChatGPT,0,catalog) != ChatPrefix + SampleModel)
                throw new Exception("Accepted model missing");
            NewDirect(pair);
            DirectRender();
            ClickTest("自动处理");
            DirectRender();
            if (pendingCalls.Count != 2 || pendingCalls.Any(c => c.Prompt.Contains("临时甲")) ||
                pendingCalls.Any(c => c.Model != ChatPrefix + "test-mini") ||
                !pendingCalls[0].Prompt.Contains("first-item") || pendingCalls[0].Prompt.Contains("second-item") ||
                !pendingCalls[1].Prompt.Contains("second-item") || pendingCalls[1].Prompt.Contains("first-item"))
                throw new Exception("Independent item isolation");
            ClickTest("确认独立，并行发送两次");
            if (!work.Isolated || work.Total != 120 || RequestsUsed != 3) throw new Exception("Isolated usage");
            NewDirect(pair.Replace("独立任务","独立任务（允许合并）"));
            DirectRender();
            ClickTest("自动处理");
            DirectRender(path,"batch-shared");
            if (pendingCalls.Count != 1 || !pendingCalls[0].Prompt.Contains("first-item") ||
                !pendingCalls[0].Prompt.Contains("second-item") || pendingCalls[0].Prompt.Contains("临时甲"))
                throw new Exception("Shared payload");
            ClickTest("确认发送一次");
            DirectRender(path,"number-check");
            if (!Seen("编号有遗漏") || Descendants(body).OfType<Button>().Any(b =>
                System.Windows.Automation.AutomationProperties.GetName(b) == "验收通过")) throw new Exception("Missing coverage gate");
            if (work.Isolated || RequestsUsed != 4 || FixtureGateway.requests.Count != 4 ||
                FixtureGateway.requests.Any(s => s.Contains("临时甲") || s.Contains("已交") || s.Contains("设计")) ||
                FixtureGateway.unsafeRequest) throw new Exception("Shared usage or isolation");
            ClearWork();
            FixtureGateway.variant = "";
            FixtureGateway.connections = FixtureGateway.peak = 0;
            FixtureGateway.requests.Clear();
            FixtureGateway.sessions.Clear();
            Console.WriteLine("Batch: local-only, mixed, revisions, review, isolated pair, explicit merging, ambiguous inputs OK");
        }
        void VerifyAutomatic(string path) {
            CheckLocalText();
            ClearWork();
            FixtureGateway.variant = "llama";
            DirectRender();
            ClickTest("连接权限");
            DirectRender();
            ClickTest("仅允许本机");
            var props = new Uri("http://127.0.0.1:8080/props");
            if (FixtureGateway.connections != 2 || allowLlama || PermittedLocalRequest(props,null,false,null) ||
                pendingCalls != null || work != null) throw new Exception("Optional endpoint queried without permission");
            DirectRender();
            ClickTest("更改权限");
            DirectRender();
            Descendants(body).OfType<CheckBox>().Single().IsChecked = true;
            ClickTest("仅允许本机");
            DirectRender(path,"llama-ready");
            if (!Seen("已找到 llama.cpp") || !allowLlama || pendingCalls != null || work != null ||
                !PermittedLocalRequest(props,null,false,null) || PermittedLocalRequest(props,null,true,null) ||
                PermittedLocalRequest(new Uri("http://127.0.0.1:8080/slots"),null,false,null)) throw new Exception("llama.cpp opt-in");
            ClickTest("分析示例");
            ClickTest("自动处理");
            DirectRender();
            if (localPort != Llama || pendingCalls.Single().Model != "local.gguf" || lastSource != "")
                throw new Exception("llama.cpp selection");
            FixtureGateway.variant = "llama-proxy";
            ClickTest("确认发送一次");
            if (!work.Incomplete || RequestsUsed != 0 || FixtureGateway.unsafeRequest) throw new Exception("Changed llama.cpp process");
            NewDirect(ThinkingTask);
            FixtureGateway.variant = "llama-sleep";
            DirectRender();
            ClickTest("自动处理");
            if (pendingCalls != null || FixtureGateway.unsafeRequest) throw new Exception("Sleeping endpoint");
            ClearWork();
            if (allowLlama || PermittedLocalRequest(props,null,false,null)) throw new Exception("Optional permission reset");
            FixtureGateway.connections = 0;
            FixtureGateway.variant = "";
            Console.WriteLine("Empty-input check, opt-in llama.cpp, changed server, sleep and scope reset OK");
            var warm = new LocalCatalog { Port = Ollama, Models = new[] { "a","b","c" } };
            warm.Sizes["a"] = 2; warm.Sizes["b"] = 5; warm.Sizes["c"] = 50;
            warm.Warm.UnionWith(new[] {"a","b"});
            if (AutoLocalModel(warm,Effort(ThinkingTask),"") != "b" ||
                AutoLocalModel(warm,Effort("短问答"),"") != "a" || AutoLocalModel(warm,Complexity.Detailed,"a") != "a" ||
                AutoLocalModel(warm,Complexity.Detailed,"c") != "b" || AutoLocalModel(warm,Complexity.Short,"deleted") != "a")
                throw new Exception("Local ranking");
            warm.Warm.Clear();
            if (AutoLocalModel(warm,Complexity.Detailed,"") != "a") throw new Exception("Expensive cold load");
            Console.WriteLine("Routing: short and detailed tasks, confirmed preference, absent or cold model OK");
            if (RegisteredCodex() != "" || LocateCodex() != "" ||
                !OfficialPackage("OpenAI.Codex_26.1.2.3_x64__2p2nqsd0c76g0") ||
                OfficialPackage("OpenAI.Codex_26.1.2.3_x64__fake") ||
                PackageCliPath(@"C:\Untrusted\codex.exe")) throw new Exception("Package discovery scope");
            ClearWork();
            DirectRender();
            if (!LocalOnly || canMatch || !automatic || Seen("Magpie") || Seen("登录 ChatGPT"))
                throw new Exception("Opening scope");
            string note;
            foreach (var item in new[] { SampleTask + "再给建议。", "小李周三提交\n小陈周五汇报",
                "整理待办并翻译\n小李周三提交", "整理待办\n小林周五交初稿，实际已完成",
                "统计行数\npassword=fixture", "逐行去重并排序\nA\nB", "整理待办\n整理待办\n小林今天开会",
                "整理待办，不超过1２字。小王明天检查", "整理成3行待办：小林周五交初稿",
                SampleTask.Replace("60字","8字"), CombinedSample.Replace("两行","三行"),
                CombinedSample.Replace("乙：","甲："), SampleTask.Replace("小林",new string('小',62)) })
                if (RuleResult(item,out note) != null) throw new Exception("Ambiguous auto-task");
            if (RuleResult("去除空行\n A \n  \nB",out note) != " A \nB" ||
                RuleResult("统计非空行数\nA\n\nB",out note) != "2 行" ||
                RuleResult("统计行数\nA\n\nB",out note) != "3 行" ||
                RuleResult("请帮我去掉空行：\n\n甲\n\n乙\n",out note) != "甲\n乙" ||
                RuleResult("帮我将以下文字整理为2行待办：小李下周三开会，周四交报告",out note) != "小李　下周三开会\n待定　周四交报告" ||
                RuleResult(CombinedSample,out note) != "甲\n小林　周五交初稿\n待定　周六检查格式\n乙\n小周　周二交清单\n待定　周三核对数量" ||
                RuleResult("整理待办\n小林周五交初稿",out note) != "小林　周五交初稿")
                throw new Exception("Rule mismatch");
            ClickTest("去重示例");
            ClickTest("自动处理");
            DirectRender(path,"auto-local");
            if (!work.Local || work.Total != 0 || work.Result != "苹果\n梨\n橙子" || FixtureGateway.connections != 0 || canMatch)
                throw new Exception("Rule should not check models");
            ClickTest("新任务");
            DirectRender();
            ClickTest("分析示例");
            ClickTest("自动处理");
            DirectRender(path,"scope");
            if (!permissionPage || FixtureGateway.connections != 0) throw new Exception("Discovery before permission");
            FixtureGateway.variant = "empty";
            ClickTest("仅允许本机");
            DirectRender(path,"missing");
            if (directText.Replace("\r\n","\n") != ThinkingTask || !LocalOnly || pendingCalls != null || FixtureGateway.connections != 2 ||
                embedded.Active || !Seen("未查询账号")) throw new Exception("Unexpected fallback");
            ClickTest("更改权限");
            DirectRender();
            FixtureGateway.variant = "chat-ready";
            ClickTest("允许本机和已有账号");
            DirectRender(path,"account-match");
            if (LocalOnly || provider != Provider.ChatGPT || pendingCalls.Single().Model != ChatPrefix + SampleModel ||
                FixtureGateway.requests.Count != 0) throw new Exception("Chat reuse");
            RememberModel(ChatPrefix + "test-mini");
            CancelPreview();
            DirectRender();
            ClickTest("自动处理");
            DirectRender();
            if (pendingCalls.Single().Model != ChatPrefix + "test-mini" || !Seen("沿用本窗口")) throw new Exception("Window preference");
            FixtureGateway.variant = "removed";
            ClickTest("确认发送一次");
            if (!work.Incomplete || work.Total != 0 || RequestsUsed != 0 || FixtureGateway.requests.Count != 0)
                throw new Exception("Stale gateway model should not count or dispatch");
            NewDirect(ThinkingTask);
            FixtureGateway.variant = "chat-ready";
            DirectRender();
            ClickTest("自动处理");
            DirectRender();
            ClickTest("返回修改");
            FixtureGateway.variant = "codex-ready";
            DirectRender();
            ClickTest("自动处理");
            if (provider != Provider.Codex || pendingCalls.Single().Model != "Codex 默认模型") throw new Exception("CLI reuse");
            FixtureGateway.variant = "empty";
            DirectRender();
            ClickTest("确认发送一次");
            if (!work.Incomplete || RequestsUsed != 0 || work.Total != 0) throw new Exception("CLI sign-out");
            NewDirect(ThinkingTask);
            DirectRender();
            FixtureGateway.variant = "local";
            ClickTest("更改权限");
            DirectRender();
            ClickTest("仅允许本机");
            DirectRender(path,"auto-preview");
            if (!LocalOnly || !canMatch || provider != Provider.Local || pendingCalls.Single().Model != "demo:latest" ||
                workerPath != null || acceptedPicks.Count != 0 || embedded.Active || FixtureGateway.unsafeRequest || FixtureGateway.requests.Count != 0)
                throw new Exception("Scope revoke");
            foreach (string state in new[] { "warm", "warm-404", "warm-stale" }) {
                CancelPreview();
                FixtureGateway.variant = state;
                DirectRender();
                ClickTest("自动处理");
                if (pendingCalls.Single().Model != (state == "warm" ? "large" : "small") ||
                    catalog.Length != 2 || FixtureGateway.unsafeRequest || RequestsUsed != 0) throw new Exception("Ollama " + state);
            }
            ClearWork();
            FixtureGateway.connections = 0;
            lastSource = FixtureGateway.variant = "";
            if (!LocalOnly || canMatch || pendingCalls != null) throw new Exception("Reset permissions");
            Console.WriteLine("Automatic: local rules, ambiguous tasks, scope, local model, saved subscriptions, revocation and no POST OK");
        }
        void VerifyDirect(string path) {
            VerifyAutomatic(path);
            VerifyBatch(path);
            VerifyTextRoutes(path);
            VerifySharedPreview(path);
            VerifyApprovedText(path);
            ResetManualTest();
            if (provider != Provider.ChatGPT || embedded.Active ||
                LocalList(SampleTask) != "小林　周五交初稿\n待定　周六检查格式" ||
                LocalList("王琳 周一汇报\n小朱昨天已完成") != null ||
                LocalList("王琳 周一汇报\n小朱周五提交") != "王琳　周一汇报\n小朱　周五提交" ||
                LocalList("小王周一改为周四交报告") != null ||
                LocalList("小陈明天交报告\npassword=fixture") != null ||
                LocalList("小陈今天确定是否发货") != null)
                throw new Exception("Local eligibility");
            DirectRender();
            ClickTest("节省优先");
            DirectRender();
            ClickTest("填入合并示例");
            DirectRender(path, "local-offer");
            ClickTest("本机整理待办 · 0 Token");
            DirectRender(path, "local-answer");
            if (!work.Local || work.Total != 0 || RequestsUsed != 0 || FixtureGateway.connections != 0 ||
                FixtureGateway.requests.Count != 0 || work.Result != "甲\n小林　周五交初稿\n待定　周六检查格式\n乙\n小周　周二交清单\n待定　周三核对数量")
                throw new Exception("Local task invoked provider or mixed groups");
            ClickTest("验收通过");
            DirectRender();
            ClickTest("查看用量汇总");
            RenderPage(2, null, 880, 535);
            if (!Seen("每项通过的成果 0 Token") || !Seen("在本机整理")) throw new Exception("Local ledger");
            ResetManualTest();
            DirectRender();
            FixtureGateway.variant = "empty";
            ClickTest("填入待办示例");
            ClickTest("允许本机匹配");
            DirectRender(path, "no-local");
            if (!connectionError || pendingCalls != null || provider != Provider.Local || directText != SampleTask ||
                FixtureGateway.requests.Count != 0 || FixtureGateway.connections != 2 || embedded.Active)
                throw new Exception("Auto-matching fell back to cloud");
            FixtureGateway.variant = "local";
            ClickTest("重新匹配本机模型");
            DirectRender(path, "matched-preview");
            if (pendingCalls.Single().Model != "demo:latest" || FixtureGateway.unsafeRequest ||
                FixtureGateway.requests.Count != 0 || lastSource != "ollama") throw new Exception("Local match");
            CancelPreview();
            DirectRender(path, "matched");
            ResetManualTest();
            lastSource = FixtureGateway.variant = "";
            FixtureGateway.connections = 0;
            DirectRender();
            workerPath = typeof(Desk).Assembly.Location;
            ClickTest("填入待办示例");
            ClickTest("沿用 Codex 登录");
            DirectRender(path, "codex-reuse");
            if (provider != Provider.Codex || pendingCalls.Single().Model != "Codex 默认模型" ||
                pendingNative != workerPath || embedded.Active || runs.Count != 0 || FixtureGateway.connections != 0)
                throw new Exception("Codex reuse should stop before sending");
            ResetManualTest();
            DirectRender();
            if (Seen("Magpie")) throw new Exception("Unexpected provider on home page");
            const string fakeUrl = "https://auth.openai.com/api/accounts/authorize?client_id=dynamic_agent_client&agent_name_hint=magpie" +
                "&state=test&nonce=test&code_challenge=test&code_challenge_method=S256&resource=https%3A%2F%2Fapi.openai.com%2Fv1" +
                "&redirect_uri=http%3A%2F%2F127.0.0.1%3A1455%2Fauth%2Fcallback";
            if (!EmbeddedGateway.OfficialLogin(fakeUrl) || EmbeddedGateway.OfficialLogin(fakeUrl + "&state=other") ||
                EmbeddedGateway.OfficialLogin(fakeUrl.Replace("127.0.0.1", "example.org")) ||
                EmbeddedGateway.OfficialLogin(fakeUrl.Replace("auth.openai.com", "auth.openai.com.example.org")) ||
                EmbeddedGateway.OfficialLogin(fakeUrl.Replace("S256","plain")) || EmbeddedGateway.OfficialLogin(fakeUrl + "#test"))
                throw new Exception("Login URL validation");
            ClickTest("填入待办示例");
            ClickTest("登录 ChatGPT");
            DirectRender(path, "login-info");
            if (!Seen("登录可以续期") || directJob != null || embedded.Active || FixtureGateway.connections != 0)
                throw new Exception("Consent explanation started a connection");
            ClickTest("暂不登录");
            DirectRender();
            if (directText != SampleTask || FixtureGateway.connections != 0)
                throw new Exception("Declining sign-in changed task or connected");
            ClickTest("更多接入方式");
            DirectRender();
            ClickTest("连接并预览");
            if (catalog.Length != 0 || pendingCalls != null || !connectionError || directText != SampleTask)
                throw new Exception("Unrelated providers must never serve a ChatGPT task");
            ResetManualTest();
            DirectRender();
            FixtureGateway.variant = "chat";
            ClickTest("节省优先");
            DirectRender();
            ClickTest("填入待办示例");
            ClickTest("登录 ChatGPT");
            DirectRender();
            ClickTest("继续到 OpenAI");
            if (catalog.Length != 2 || pendingCalls.Single().Model != "chatgpt-api/gpt-5.6-luna" ||
                pendingCalls.Single().Prompt != "仅整理文字，不调用工具，不虚构。\n\n" + SampleTask ||
                lastSource != "chatgpt" || FixtureGateway.requests.Count != 0) throw new Exception("ChatGPT reuse or model pinning");
            ResetManualTest();
            RestoreSource();
            DirectRender();
            if (!Seen("上次使用 ChatGPT") || embedded.Active) throw new Exception("Connection not remembered");
            ClickTest("节省优先");
            DirectRender();
            ClickTest("填入待办示例");
            ClickTest("连接并预览");
            if (pendingCalls.Single().Model != "chatgpt-api/gpt-5.6-luna" || FixtureGateway.requests.Count != 0)
                throw new Exception("Existing login requested again");
            CancelPreview();
            DirectRender();
            var choice = Descendants(body).OfType<ComboBox>().Single();
            choice.SelectedItem = "test-mini";
            if (PreferredModel("审查",true) != "chatgpt-api/test-mini") throw new Exception("Explicit chat model changed");
            choice.SelectedItem = "gpt-5.6-luna";
            DirectRender();
            ClickTest("预览任务");
            DirectRender();
            ClickTest("确认发送一次");
            DirectRender();
            if (SampleComparison(work) != "" || FixtureGateway.requests.Count != 1 || work.Total != 100)
                throw new Exception("Unaccepted sample or missing simulated usage");
            ClickTest("验收通过");
            DirectRender();
            if (!SampleComparison(work).Contains("3,600 → 33") || !SampleComparison(work).Contains("减少 3,600") ||
                !SampleComparison(work).Contains("449 → 65")) throw new Exception("Sample math");
            var completed = work.Calls.Single();
            completed.Answer.Model = "other";
            if (SampleComparison(work) != "") throw new Exception("Mismatched model compared");
            completed.Answer.Model = "gpt-5.6-luna";
            completed.Answer.Tokens = null;
            if (SampleComparison(work) != "") throw new Exception("Missing usage compared");
            FixtureGateway.requests.Clear();
            FixtureGateway.variant = "";
            ResetManualTest();
            foreach (string address in new[] { "file:///tmp", "http://example.org/v1", "https://example.org/?key=fixture",
                "https://name:pw@example.org", "http://127.0.0.1.evil.example/v1" }) {
                try { GatewayRoot(Provider.Compatible, address); throw new Exception("Bad endpoint allowed"); }
                catch (ConnectionIssue) {}
            }
            if (GatewayRoot(Provider.Compatible, "http://127.0.0.1:11434/v1").Port != 11434 ||
                SplitTasks("整理资料\n\n然后根据上述资料做汇总").Length != 1) throw new Exception("Local or dependency");
            VerifyConnectionEditing();
            ClickTest("更多接入方式");
            DirectRender();
            ClickTest("外部 Magpie");
            DirectRender();
            FixtureGateway.connections = 0;
            EditorNamed("直接输入任务").Text = "整理三条待办\npassword=masked-demo";
            FixtureGateway.variant = "wrong";
            ClickTest("连接 Magpie");
            if (catalog.Length > 0 || FixtureGateway.connections != 1) throw new Exception("Gateway identity");
            DirectRender();
            FixtureGateway.variant = "";
            ClickTest("连接 Magpie");
            if (catalog.Length != 3 || mainModel != "group/route" || limitedKey != true ||
                FixtureGateway.requests.Count != 0) throw new Exception("Discovery");
            if (PreferredModel("短文", false) != "group/route") throw new Exception("User route lost");
            mainModel = "simple/pro";
            if (PreferredModel("短文", false) != "simple/mini") throw new Exception("Light model suggestion");
            mainModel = "group/route";
            cheapModel = "simple/mini";
            expertModel = "simple/pro";
            if (PreferredModel("整理", false) != cheapModel || PreferredModel("审查", false) != expertModel)
                throw new Exception("Role selection");
            DirectRender();
            ClickTest("质量优先");
            DirectRender(path, "connected");
            ClickTest("预览任务");
            DirectRender(path, "preview");
            if (pendingCalls.Single().Model != mainModel || pendingCalls.Single().Prompt.Contains("masked-demo"))
                throw new Exception("Preview payload");
            ClickTest("返回修改");
            if (FixtureGateway.requests.Count != 0) throw new Exception("Unapproved send");
            DirectRender();
            ClickTest("预览任务");
            DirectRender();
            ClickTest("确认发送一次");
            if (!work.PendingReview || work.Total != 60 || FixtureGateway.requests.Count != 1 ||
                work.Calls[0].Answer.Cached != 17) throw new Exception("Draft boundary");
            DirectRender(path, "draft");
            if (!Seen("未缓存输入 25") || !Seen("缓存输入 17") || !Seen("预览文字")) throw new Exception("Usage parts");
            ClickTest("预览独立复核");
            if (pendingCalls.Single().Model != expertModel || !pendingCalls.Single().Prompt.Contains("已整理三条待办") || FixtureGateway.requests.Count != 1)
                throw new Exception("Review approval");
            DirectRender();
            ClickTest("确认发送一次");
            if (!work.Reviewed || work.Total != 120 || !work.Result.Contains("补充负责人")) throw new Exception("Review result");
            DirectRender(path, "review");
            ClickTest("要求修改");
            DirectRender();
            EditorNamed("返工要求").Text = "补上时间";
            ClickTest("预览修改");
            DirectRender();
            ClickTest("确认发送一次");
            if (work.Total != 180 || work.Revisions != 1 || !work.PendingReview) throw new Exception("Rework cost");
            DirectRender();
            ClickTest("预览独立复核");
            var revised = pendingCalls.Single().Prompt;
            if (!revised.Contains("补上时间") || !revised.Contains("按要求修改完成") || revised.Contains("补充负责人"))
                throw new Exception("Review should receive the requirements and only the current draft");
            DirectRender();
            ClickTest("返回修改");
            DirectRender();
            ClickTest("跳过复核，验收初稿");
            DirectRender();
            ClickTest("设为参照");
            DirectRender();
            ClickTest("新任务");
            DirectRender();
            ClickTest("效率优先");
            DirectRender();
            EditorNamed("直接输入任务").Text = "整理条目甲\n\n列出条目乙";
            ClickTest("预览任务");
            DirectRender(path, "parallel");
            FixtureGateway.pair = new TaskCompletionSource<bool>();
            FixtureGateway.peak = 0;
            ClickTest("确认独立，并行发送两次");
            FixtureGateway.pair = null;
            var sentPair = FixtureGateway.requests.Skip(3).ToArray();
            if (work.Total != 120 || FixtureGateway.peak != 2 || sentPair.Length != 2 ||
                sentPair.Count(s => s.Contains("条目甲") && !s.Contains("条目乙")) != 1 ||
                sentPair.Count(s => s.Contains("条目乙") && !s.Contains("条目甲")) != 1)
                throw new Exception("Parallel isolation: total=" + work.Total + ", peak=" + FixtureGateway.peak + ", calls=" + sentPair.Length);
            DirectRender();
            ClickTest("验收通过");
            DirectRender();
            ClickTest("任务难度与验收标准一致，比较");
            DirectRender(path, "comparison");
            if (!Seen("减少 60")) throw new Exception("Task comparison");
            RenderPage(2, null, 880, 535);
            if (!Seen("每项通过的成果 150 Token") || !Seen("已知用量 300") || !Seen("未缓存输入 125"))
                throw new Exception("Accepted ledger");
            DirectRender();
            ClickTest("新任务");
            DirectRender();
            ClickTest("兼容 API / 本地模型");
            secretBox.Password = "fixture-only";
            DirectRender();
            ClickTest("读取模型");
            DirectRender();
            if (catalog.Length == 0) throw new Exception("API discovery");
            ClickTest("连接设置");
            DirectRender();
            EditorNamed("API 地址").Text = "http://127.0.0.1:11435/v1";
            surface.UpdateLayout();
            if (ModelField().Items.Count > 0 || ModelField().Text != "" || secretBox.Password != "" ||
                Descendants(body).OfType<ComboBox>().Count() != 1) throw new Exception("Stale API selection");
            var field = Descendants(ModelField()).OfType<TextBox>().Single();
            field.Text = "local-model:7b";
            secretBox.Password = "fixture-only";
            if (mainModel != field.Text) throw new Exception("Typed API model");
            ClickTest("节省优先");
            directText = "fixture task";
            limitText = "60";
            DirectRender();
            ClickTest("预览任务");
            if (pendingCalls.Single().Model != "local-model:7b" || CurrentRoot().Port != 11435)
                throw new Exception("Typed model changed");
            DirectRender();
            ClickTest("确认发送一次");
            DirectRender();
            if (work.Total != 60 || !Seen("暂停追加请求")) throw new Exception("Reminder");
            foreach (var variant in new[] { "limit", "missing", "redirect", "conflict", "unauthorized", "incomplete" }) {
                FixtureGateway.variant = variant;
                NewDirect();
                directText = "fixture task";
                PreviewCalls("new");
                DirectRender();
                int before = FixtureGateway.requests.Count;
                ClickTest("确认发送一次");
                DirectRender();
                bool unknown = variant == "missing" || variant == "conflict";
                if (work.Total != null || work.Incomplete == unknown || FixtureGateway.requests.Count != before + 1 ||
                    Seen("do not show this") || (variant == "limit" && !Seen("密钥限额"))) throw new Exception("Evidence: " + variant);
            }
            NewDirect();
            FixtureGateway.variant = "wait";
            directText = "cancel";
            PreviewCalls("new");
            var running = ExecutePending();
            directJob.Cancel();
            var until = DateTime.UtcNow.AddSeconds(5);
            while (!running.IsCompleted && DateTime.UtcNow < until)
                Dispatcher.Invoke(DispatcherPriority.Background, new Action(() => {}));
            if (!running.IsCompleted || !work.Incomplete || FixtureGateway.unsafeRequest) throw new Exception("Cancel / request scope");
            NewDirect();
            DirectRender();
            ClickTest("原生 Codex");
            if (secretBox.Password.Length > 0 || catalog.Length != 0) throw new Exception("Credentials retained across targets");
            workerPath = typeof(Desk).Assembly.Location;
            directText = "核对三项材料";
            DirectRender();
            ClickTest("预览任务");
            workerPath = "";
            DirectRender();
            ClickTest("确认发送一次");
            if (work.Total != 50 || work.Result != "第一份成稿" || work.NativePath != typeof(Desk).Assembly.Location)
                throw new Exception("Native direct");
            revision = "检查字数";
            PreviewCalls("revise");
            if (pendingNative != work.NativePath) throw new Exception("Native path changed after approval");
            CancelPreview();
            ResetManualTest();
            directMode = 2;
            FromLocalText("按行号分析报错\n\nL1 failed");
            if (directMode != 1 || !directText.Contains("L1 failed")) throw new Exception("Local material split");
            ResetManualTest();
            if (work != null || secretBox.Password.Length != 0 || benchmarkWork != null || directText.Length != 0 || runs.Count != 0)
                throw new Exception("Direct reset");
            Console.WriteLine("Offline: first preview, key/address reset, typed model, pinned CLI, 3 connections, 4 modes, isolated parallel, review, retry accounting, comparison, unknown totals, limit, cancellation OK");
        }
    }
}
#endif
