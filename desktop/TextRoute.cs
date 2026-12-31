using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ForkGauge {
    partial class Desk {
        // Only a direct, literal GPT model can have a same-name text route.
        // A name is not evidence of account identity, terms or quality.
        const string ChatDestination = "OpenAI  ·  ChatGPT  ·  api.openai.com";
        static string TextTarget(string original) {
            if (!ValidModel(original) || !Regex.IsMatch(original, @"^codex/gpt-[a-z0-9]+(?:[.-][a-z0-9]+)*\z",
                RegexOptions.CultureInvariant)) return null;
            string target = ChatPrefix + original.Substring("codex/".Length);
            return ChatModel(target) ? target : null;
        }
        string TextAlternative(Call call) {
            if (provider != Provider.Magpie && provider != Provider.BuiltIn) return null;
            string original = call.OriginalModel ?? call.Model;
            string target = TextTarget(original);
            return target != null && catalog.Contains(original) && catalog.Contains(target) ? target : null;
        }
        bool NewGatewayPreview() {
            return pendingCalls != null && pendingKind == "new" && directJob == null &&
                (provider == Provider.Magpie || provider == Provider.BuiltIn) && !LocalOnly;
        }
        void ToggleAlternative() {
            if (!NewGatewayPreview()) return;
            if (pendingCalls.All(c => c.OriginalModel != null)) {
                foreach (var c in pendingCalls) { c.Model = c.OriginalModel; c.OriginalModel = null; }
                DropTextAccount();
            } else {
                if (pendingCalls.Any(c => c.OriginalModel != null || TextAlternative(c) == null)) return;
                foreach (var c in pendingCalls) { c.OriginalModel = c.Model; c.Model = TextAlternative(c); }
            }
            routeNotice = "";
            RefreshDirect();
        }

        // Keep the original connection intact until the new preview is confirmed.
        // No discovery of other profiles, interactive login or inherited key.
        EmbeddedGateway textAccount;
        string[] textCatalog;
        string routeNotice = "";
        void DropTextAccount() {
            if (textAccount != null) textAccount.Dispose();
            textAccount = null;
            textCatalog = null;
            routeNotice = "";
        }
        bool CanCheckTextAccount() {
            if (!NewGatewayPreview() || compactInstall || !canMatch || directMode == 3 ||
                secretBox.Password.Length != 0 || limitedKey != false || textAccount != null ||
                (provider == Provider.Magpie && port != "3425") ||
                pendingCalls.Select(c => c.Model).Distinct().Count() != 1 ||
                pendingCalls.Any(c => c.OriginalModel != null || !catalog.Contains(c.Model) ||
                    TextTarget(c.Model) == null || TextAlternative(c) != null)) return false;
#if PREVIEW
            return FixtureGateway.variant.StartsWith("own-text", StringComparison.Ordinal);
#else
            return HasProfile("ChatGPT-1","logins.json");
#endif
        }
        async Task CheckTextAccount() {
            if (!CanCheckTextAccount()) return;
            var calls = pendingCalls;
            string target = TextTarget(calls[0].Model);
            var probe = new EmbeddedGateway();
            directJob = new CancellationTokenSource();
            directJob.CancelAfter(12000);
            try {
                Draw();
                var cancel = directJob.Token;
                // A restricted or unverified gateway must stay on its own route.
                SetGatewayLimit(null);
                SetGatewayLimit(await ReadLimit(CurrentRoot(),ServiceKey(),cancel));
                if (limitedKey != false) {
                    routeNotice = "原网关限额已变化或无法确认。保留原预览，没有检查其他账号或发送任务。";
                    return;
                }
                cancel.ThrowIfCancellationRequested();
                await probe.Ensure(cancel,true);
                var names = await ModelCatalog(Provider.ChatGPT,probe.Root,probe.Key,cancel,true);
                cancel.ThrowIfCancellationRequested();
                if (closed || calls != pendingCalls || LocalOnly) return;
                if (!names.Contains(target)) {
                    routeNotice = "已有 ChatGPT 目录未列出同名模型。保留原预览，未发送任务。";
                    return;
                }
                textCatalog = names;
                textAccount = probe;
                routeNotice = "";
                foreach (var c in calls) { c.OriginalModel = c.Model; c.Model = target; }
            } catch (Exception) {
                routeNotice = "未能确认已有 ChatGPT 同名模型。保留原预览，未登录或发送任务。";
            } finally {
                if (probe != textAccount) probe.Dispose();
                directJob.Dispose();
                directJob = null;
                if (!closed) RefreshDirect();
            }
        }
        async Task<bool> ConfirmOriginalLimit() {
            directJob = new CancellationTokenSource();
            directJob.CancelAfter(5000);
            bool? verified = null;
            try {
                Draw();
                verified = await ReadLimit(CurrentRoot(),ServiceKey(),directJob.Token);
                if (directJob.IsCancellationRequested) verified = null;
            } catch (Exception) { verified = null; }
            finally {
                directJob.Dispose();
                directJob = null;
            }
            if (closed) return false;
            if (verified == false) return true;
            SetGatewayLimit(verified);
            ToggleAlternative();
            routeNotice = "原网关限额已变化或无法确认。已恢复原预览，没有发送任务。";
            RefreshDirect();
            return false;
        }
        void UseTextAccount() {
            if (textAccount == null) return;
            if (LocalOnly || !canMatch || secretBox.Password.Length != 0 || limitedKey != false ||
                pendingCalls.Any(c => c.Model != TextTarget(c.OriginalModel) || !textCatalog.Contains(c.Model)))
                throw new ConnectionIssue("连接或授权已改变，请重新预览。");
            if (textAccount.Root == null) throw new ConnectionIssue("ChatGPT 连接已断开，请重新预览。");
            ForgetAnswer();
            embedded.Dispose();
            embedded = textAccount;
            textAccount = null;
            ForgetConnection();
            catalog = textCatalog;
            textCatalog = null;
            provider = Provider.ChatGPT;
            mainModel = pendingCalls[0].Model;
            settings = false;
            connectionNote = "已选择此前授权的 ChatGPT 文本通道。";
        }
        void ShowTextChoices() {
            if (!NewGatewayPreview()) return;
            bool changed = pendingCalls.All(c => c.OriginalModel != null);
            if (changed || pendingCalls.All(c => TextAlternative(c) != null)) {
                string info = textAccount != null ?
                    "已改选 ForkGauge 单独授权的 ChatGPT，使用该账号额度，原网关设置不适用。请核对提供方和账号。" :
                    changed ? "已改选同一网关的 chatgpt-api 路由。正文未改，确认前请核对实际提供方、账号和费用。" :
                    "同一网关有同名 chatgpt-api 模型，可避开 Magpie 的 Codex 基础指令。两条路由的账号、质量与费用可能不同。";
                if (pendingCalls.Count > 1) info += "两项仍分别发送。";
                Add(Box(Ends(Type(info,13,Sub), Secondary(changed ? "恢复 Codex 预览" : "改用同名文本通道预览",ToggleAlternative))));
            } else if (CanCheckTextAccount()) {
                Add(Box(Ends(Type("也可检查 ForkGauge 已授权的 ChatGPT。可能联网刷新授权。仅同名模型可重新预览，会使用另一连接与额度。",13,Sub),
                    Secondary("检查已有 ChatGPT 同名模型",async () => await CheckTextAccount()))));
            }
            if (routeNotice != "") Add(Note(routeNotice));
        }
    }
}
