#if PREVIEW
using System;
using System.Linq;

namespace ForkGauge {
    partial class Desk {
        const string FixedTranslation = "翻译成中文，保留编号和时区。\nA07 ships at 15:30 UTC.";
        void ResetTextTest(string variant = "") {
            if (FixtureGateway.unsafeRequest) throw new Exception("Fixture saw an unsafe request");
            ResetManualTest();
            lastSource = "";
            provider = Provider.Magpie;
            catalog = new [] { "codex/" + SampleModel, ChatPrefix + SampleModel };
            mainModel = catalog[0];
            limitedKey = false;
            directText = FixedTranslation;
            FixtureGateway.variant = variant;
            FixtureGateway.requests.Clear();
            FixtureGateway.routes.Clear();
            FixtureGateway.connections = FixtureGateway.peak = 0;
            FixtureGateway.sessions.Clear();
        }
        void VerifyTextRoutes(string path) {
            ResetTextTest("chat");
            foreach (var name in new[] { "group/foo", "codex/gpt-5/one", "codex/gpt-", "codex/gpt-5 @high",
                "chatgpt-api/gpt-5.6-luna", "codex/gpt-5:vendor", "CODEX/gpt-5", "" })
                if (TextTarget(name) != null) throw new Exception("Nonliteral alias");
            directText = "独立任务\n翻译 project-one\n---\n翻译 project-two";
            PreviewCalls("new");
            var originals = pendingCalls.Select(c => c.Prompt).ToArray();
            DirectRender();
            ClickTest("改用同名文本通道预览");
            DirectRender(path,"two-text");
            if (pendingCalls.Any(c => c.Model != ChatPrefix + SampleModel) || pendingCalls.Count != 2 ||
                !pendingCalls.Select(c => c.Prompt).SequenceEqual(originals) || FixtureGateway.requests.Count != 0)
                throw new Exception("Isolation changed");
            ClickTest("确认独立，并行发送两次");
            if (!work.Isolated || FixtureGateway.routes.Count != 2 || FixtureGateway.sessions.Count != 2 ||
                FixtureGateway.routes.Any(s => s != ChatPrefix + SampleModel) ||
                !FixtureGateway.requests.OrderBy(x => x).SequenceEqual(originals.OrderBy(x => x)))
                throw new Exception("Text route crossed sessions");

            ResetTextTest("own-text");
            catalog = new[] {mainModel};
            PreviewCalls("new");
            string prompt = pendingCalls[0].Prompt;
            foreach (var limit in new bool?[] { true, null }) {
                limitedKey = limit;
                if (CanCheckTextAccount()) throw new Exception("Cross-account option under unknown or restricted quota");
            }
            limitedKey = false;
            port = "4500";
            if (CanCheckTextAccount()) throw new Exception("Custom endpoint");
            port = "3425";
            if (!CanCheckTextAccount()) throw new Exception("Missing same-name account option");
            DirectRender();
            FixtureGateway.variant = "own-text-limit";
            ClickTest("检查已有 ChatGPT 同名模型");
            if (textAccount != null || FixtureGateway.connections != 1 || FixtureGateway.requests.Any() ||
                limitedKey != true || CanCheckTextAccount() || !Seen("当前网关身份已设置限额") ||
                !connectionNote.Contains("已设置密钥限额") || Seen("没有硬限额"))
                throw new Exception("Limit recheck");
            ResetTextTest("own-text-unknown");
            catalog = new[] {mainModel};
            PreviewCalls("new");
            DirectRender();
            ClickTest("检查已有 ChatGPT 同名模型");
            if (textAccount != null || FixtureGateway.connections != 1 || FixtureGateway.requests.Any() ||
                limitedKey != null || CanCheckTextAccount() || !Seen("网关限额未知") ||
                !connectionNote.Contains("网关限额未知") || Seen("没有硬限额"))
                throw new Exception("Unverified limit was treated as unrestricted");
            ResetTextTest("own-text");
            catalog = new[] {mainModel};
            PreviewCalls("new");
            FixtureGateway.variant = "own-text-absent";
            DirectRender();
            ClickTest("检查已有 ChatGPT 同名模型");
            if (textAccount != null || !Seen("未列出同名模型") || pendingCalls[0].Model != mainModel ||
                pendingCalls[0].Prompt != prompt || FixtureGateway.requests.Any()) throw new Exception("Missing exact model");
            FixtureGateway.variant = "own-text";
            DirectRender();
            ClickTest("检查已有 ChatGPT 同名模型");
            DirectRender(path,"existing-chat");
            if (textAccount == null || !Seen("api.openai.com") || provider != Provider.Magpie || catalog.Length != 1 ||
                pendingCalls[0].Prompt != prompt || FixtureGateway.requests.Any()) throw new Exception("Probe sent or committed");
            ClickTest("恢复 Codex 预览");
            if (textAccount != null || pendingCalls[0].Model != mainModel || pendingCalls[0].Prompt != prompt ||
                FixtureGateway.requests.Any()) throw new Exception("Account preview undo");
            DirectRender();
            ClickTest("检查已有 ChatGPT 同名模型");
            DirectRender();
            ClickTest("返回修改");
            if (textAccount != null || provider != Provider.Magpie || pendingCalls != null) throw new Exception("Candidate leaked");
            PreviewCalls("new");
            DirectRender();
            ClickTest("检查已有 ChatGPT 同名模型");
            DirectRender();
            ClickTest("确认发送一次");
            if (FixtureGateway.routes.Single() != ChatPrefix + SampleModel || FixtureGateway.requests.Single() != prompt ||
                textAccount != null || provider != Provider.ChatGPT || work.Source != ChatDestination ||
                RequestsUsed != 1 || lastSource == "chatgpt") throw new Exception("Separate text route");
            ResetTextTest("own-text");
            catalog = new[] {mainModel};
            PreviewCalls("new");
            DirectRender();
            ClickTest("检查已有 ChatGPT 同名模型");
            FixtureGateway.variant = "own-text-limit";
            DirectRender();
            ClickTest("确认发送一次");
            if (textAccount != null || provider != Provider.Magpie || pendingCalls[0].Model != mainModel ||
                limitedKey != true || RequestsUsed != 0 || FixtureGateway.requests.Any() || !Seen("恢复原预览"))
                throw new Exception("Original gateway restricted after preview");
            ResetTextTest("own-text");
            catalog = new[] {mainModel};
            PreviewCalls("new");
            DirectRender();
            ClickTest("检查已有 ChatGPT 同名模型");
            FixtureGateway.variant = "own-text-absent";
            DirectRender();
            ClickTest("确认发送一次");
            if (!work.Incomplete || RequestsUsed != 0 || FixtureGateway.requests.Any())
                throw new Exception("Catalog changed, no retry expected");
            ResetTextTest();
            Console.WriteLine("Routes: independent same-name pair, account preview/undo, scope, limit, catalog loss, unchanged prompt and no silent fallback OK");
        }
        void VerifySharedPreview(string path) {
            ResetTextTest("chat");
            foreach (var bad in new[] {"第 2 项\n第 3 项 答复", "第2项 A\n第2项 B", "第2项 A\n第3项：**",
                "第3项 C\n第2项 B\n第1项 A","第1项 A\n第2项 B"})
                if (CoversItems(new[] {2,3},bad)) throw new Exception("Invalid item coverage");
            directText = "独立任务\n去重\nno-export\nno-export\n---\n翻译 item-one\n---\n翻译 item-two";
            requestLimit = "1";
            PreviewCalls("new");
            DirectRender();
            if (pendingCalls.Count != 2 || RoomFor(2) || !Seen("发送已暂停")) throw new Exception("Preview before sharing");
            ClickTest("改用同名文本通道预览");
            DirectRender();
            ClickTest("允许共享，合并预览");
            DirectRender(path,"join-once");
            var joined = pendingCalls.Single();
            if (joined.Model != ChatPrefix + SampleModel || !joined.Prompt.Contains("第 2 项\n翻译 item-one") ||
                !joined.Prompt.Contains("第 3 项\n翻译 item-two") || joined.Prompt.Contains("no-export") ||
                !RoomFor(1) || FixtureGateway.requests.Any()) throw new Exception("Shared preview changed route or privacy");
            ClickTest("恢复隔离预览");
            if (pendingCalls.Count != 2 || !pendingBatch.Separate || pendingCalls[0].Prompt.Contains("item-two") ||
                pendingCalls[1].Prompt.Contains("item-one") || pendingCalls.Any(c => c.Model != joined.Model))
                throw new Exception("Lost isolation on undo");
            CancelPreview();
            PreviewCalls("new");
            if (pendingCalls.Count != 2 || !pendingBatch.Separate) throw new Exception("Sharing consent persisted");
            DirectRender();
            ClickTest("允许共享，合并预览");
            FixtureGateway.variant = "shared-ok";
            DirectRender();
            ClickTest("确认发送一次");
            DirectRender();
            if (!Seen("已核对分项编号") || work.ModelItems != 2 || work.LocalItems != 1 ||
                FixtureGateway.requests.Single().Contains("no-export") || work.Total != 60) throw new Exception("Shared answer");
            ClickTest("验收通过");
            if (!work.Accepted || RequestsUsed != 1 || CanKeepAnswer()) throw new Exception("Shared acceptance");
            ResetTextTest();
            Console.WriteLine("Join: one remaining slot, explicit share/undo, same route, 2 -> 1 POST, local data excluded, missing/blank/duplicate IDs blocked OK");
        }
        void VerifyApprovedText(string path) {
            ResetTextTest("chat");
            foreach (var bad in new[] {"请翻译今天的新闻","整理后复核","改写另一个版本","整理一下\npassword=mock",
                "查询天气","写个方案","translate the latest article", "整理并验证","翻译上次内容","请重新润色","总结\n〔疑似敏感行已隐藏〕"})
                if (FixedText(bad)) throw new Exception("Non-static request offered for reuse");
            PreviewCalls("new");
            DirectRender();
            ClickTest("确认发送一次");
            if (HasAnswer() || CanKeepAnswer()) throw new Exception("Automatic caching");
            DirectRender();
            ClickTest("验收通过");
            if (HasAnswer() || !CanKeepAnswer()) throw new Exception("Expected explicit opt in");
            var original = work.Result;
            var amount = work.Total;
            DirectRender();
            ClickTest("保留供同题复用");
            if (!HasAnswer()) throw new Exception("Not pinned");
            NewDirect(FixedTranslation.Replace("07","08"));
            PreviewCalls("new");
            if (ExactAnswer(pendingKind,pendingBatch,pendingCalls)) throw new Exception("Number change");
            CancelPreview();
            directText = FixedTranslation;
            PreviewCalls("new");
            var calls = pendingCalls;
            if (!ExactAnswer("new",null,calls) || ExactAnswer("review",null,calls) || ExactAnswer("revise",null,calls) ||
                ExactAnswer("new",new BatchPlan(),calls)) throw new Exception("Replay eligibility");
            string prompt = calls[0].Prompt;
            calls[0].Prompt += " ";
            if (ExactAnswer("new",null,calls)) throw new Exception("Prompt whitespace change");
            calls[0].Prompt = prompt;
            directMode = 0;
            if (ExactAnswer("new",null,calls)) throw new Exception("Mode change");
            directMode = 1;
            provider = Provider.BuiltIn;
            if (ExactAnswer("new",null,calls)) throw new Exception("Source change");
            provider = Provider.Magpie;
            ToggleAlternative();
            if (ExactAnswer("new",null,calls)) throw new Exception("Different route");
            ToggleAlternative();
            CancelPreview();
            requestLimit = "1";
            int probes = FixtureGateway.connections;
            PreviewCalls("new");
            DirectRender(path,"reuse");
            ClickTest("复用已验收结果，不发送");
            DirectRender(path,"reopened");
            if (!work.Reopened || work.Result != original || work.Total != 0 || runs.Count != 1 ||
                original != "A07 于 UTC 15:30 发货。" ||
                runs.Single().Total != amount || RequestsUsed != 1 || reuseCount != 1 || FixtureGateway.requests.Count != 1 ||
                FixtureGateway.connections != probes) throw new Exception("Repeated usage or duplicate output");
            NewDirect(FixedTranslation);
            requestLimit = "";
            PreviewCalls("new");
            ForgetAnswer();
            UseAnswer();
            if (work != null || pendingCalls == null || FixtureGateway.requests.Count != 1)
                throw new Exception("Expired hit sent a request");
            CancelPreview();
            PreviewCalls("new");
            DirectRender();
            ClickTest("确认发送一次");
            DirectRender();
            ClickTest("验收通过");
            KeepAnswer();
            NewDirect();
            ChooseScope(false);
            if (approved != null) throw new Exception("Revoked scope");
            ResetTextTest("chat");
            automatic = true;
            PreviewCalls("new");
            DirectRender();
            ClickTest("确认发送一次");
            DirectRender();
            ClickTest("验收通过");
            KeepAnswer();
            NewDirect(FixedTranslation);
            probes = FixtureGateway.connections;
            DirectRender();
            ClickTest("自动处理");
            DirectRender(path,"reuse-offline");
            if (!reuseOnly || !Seen("没有查询账号或模型") || !ExecutePending().IsCompleted ||
                FixtureGateway.connections != probes || FixtureGateway.requests.Count != 1)
                throw new Exception("Discovery or dispatch on a local-only answer");
            ClickTest("复用已验收结果，不发送");
            if (FixtureGateway.connections != probes || !work.Reopened || work.Result != original || reuseOnly)
                throw new Exception("Offline accepted answer");
            ResetTextTest("chat");
            PreviewCalls("new");
            DirectRender();
            ClickTest("确认发送一次");
            DirectRender();
            ClickTest("验收通过");
            DirectRender();
            ClickTest("设为参照");
            NewDirect(FixedTranslation);
            PreviewCalls("new");
            ToggleAlternative();
            DirectRender();
            ClickTest("确认发送一次");
            if (RouteComparison(benchmarkWork,work) != "") throw new Exception("Unaccepted comparison");
            DirectRender();
            ClickTest("验收通过");
            if (!RouteComparison(benchmarkWork,work).Contains("服务输入 82 → 82")) throw new Exception("Exact pair");
            var second = work.Calls[0];
            second.Answer.Input = 71;
            second.Answer.Tokens = 89;
            second.Answer.Cached = null;
            if (!RouteComparison(benchmarkWork,work).Contains("减少 11") ||
                !RouteComparison(benchmarkWork,work).Contains("未缓存 65 → —")) throw new Exception("Unknown cache");
            second.Answer.Model = "mismatch";
            if (RouteComparison(benchmarkWork,work) != "") throw new Exception("Mismatched pair");
            second.Answer.Model = SampleModel;
            work.WireStamp = TextStamp(FixedTranslation);
            if (RouteComparison(benchmarkWork,work) != "" || FixtureGateway.requests.Count != 2)
                throw new Exception("Mismatched wire or extra dispatch");
            ResetTextTest();
            ClearWork();
            Console.WriteLine("Receipts: exact accepted wire pair, mismatched body/model, unknown cache and input delta OK");
            Console.WriteLine("Accepted text: explicit opt-in, exact preview, task/route/mode changes, expiry, scope, no second discovery/POST or ledger credit OK");
        }
    }
}
#endif
