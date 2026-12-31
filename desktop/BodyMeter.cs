using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace ForkGauge {
    partial class Desk {
        // Count only the text in the preview. The worker is a separate
        // read-only process with no account settings, network or user paths.
        static void CountBodies(List<Call> calls, string[] prompts) {
            var texts = prompts.ToList();
            int[] baseline = Enumerable.Repeat(-1,prompts.Length).ToArray();
            for (int i = 0; i < prompts.Length; i++) {
                if (!prompts[i].StartsWith(CompactBoundary + "\n\n",StringComparison.Ordinal)) continue;
                string previous = Instruction(1) + FullBoundary + prompts[i].Substring(CompactBoundary.Length);
                if (previous.Length > PromptLimit) continue;
                baseline[i] = texts.Count;
                texts.Add(previous);
            }
            var data = Engine(texts.ToArray(),true);
            var counts = Rows(data,"counts").Select(row => TokenValue(row,"tokens")).ToArray();
            if (counts.Length != texts.Count || counts.Any(c => !c.HasValue || c == 0)) return;
            for (int i = 0; i < prompts.Length; i++) {
                calls[i].BodyTokens = counts[i];
                if (baseline[i] >= 0) calls[i].OriginalTokens = counts[baseline[i]];
            }
        }
        readonly SemaphoreSlim meterSlot = new SemaphoreSlim(1,1);
        readonly Dictionary<Call,TextBlock> estimatesInView = new Dictionary<Call,TextBlock>();
        async void MeasurePreview(List<Call> calls) {
            var measured = calls.Select(c => new Call()).ToList();
            string[] snapshot = calls.Select(c => c.Prompt).ToArray();
            await meterSlot.WaitAsync();
            try {
                if (closed || (pendingCalls != calls && (work == null || !work.Calls.Contains(calls[0])))) return;
                await Task.Run(() => CountBodies(measured,snapshot));
                for (int i = 0; i < calls.Count; i++) {
                    calls[i].BodyTokens = measured[i].BodyTokens;
                    calls[i].OriginalTokens = measured[i].OriginalTokens;
                }
            } catch (Exception) { /* Optional. Never substitute a character ratio. */ }
            finally { meterSlot.Release(); }
            if (closed) return;
            foreach (var item in calls) {
                item.MeterFinished = true;
                TextBlock label;
                if (estimatesInView.TryGetValue(item,out label)) label.Text = InputDifference(item);
            }
            if (closed || bodyMeter == null || pendingCalls != calls) return;
            bodyMeter.Text = MeterLine(calls,true);
        }
        static string MeterLine(List<Call> calls, bool finished = false) {
            finished |= calls.All(c => c.MeterFinished);
            if (calls.Any(c => !c.BodyTokens.HasValue))
                return finished ? "正文估算不可用。请以服务回执为准。" : "正在本机估算预览文字用量…";
            long now = calls.Sum(c => c.BodyTokens.Value);
            long before = calls.Sum(c => c.OriginalTokens ?? c.BodyTokens.Value);
            return "预览正文约 " + N(now) + " Token（o200k_base）。" +
                (before > now ? "同样的正文使用旧版平衡提示约 " + N(before) + "，本次少约 " + N(before-now) + "。" : "") +
                "不含服务附加内容，实际编码和用量以回执为准。";
        }
        static bool ReportedModelMatches(Call call) {
            if (call.Answer == null || String.IsNullOrEmpty(call.Answer.Model)) return false;
            return call.Answer.Model == call.Model || ((ChatModel(call.Model) || TextTarget(call.Model) != null) &&
                call.Answer.Model == call.Model.Substring(call.Model.IndexOf('/')+1));
        }
        // Compare service counters only after the user accepts both deliveries
        // and explicitly marks them comparable. No second request for a baseline.
        static string RouteComparison(Work prior, Work current) {
            if (prior == null || current == null || prior.WireStamp == null || prior.WireStamp != current.WireStamp ||
                new[] { prior,current }.Any(w => !w.Accepted || w.Incomplete || w.Calls.Count != 1 ||
                    w.ModelItems != 0 || w.Revisions != 0 || w.Reviewed)) return "";
            var left = prior.Calls[0];
            var right = current.Calls[0];
            if (new[] {left,right}.Any(c => !c.Dispatched || !ReportedModelMatches(c) || !c.Answer.Tokens.HasValue ||
                !c.Answer.Input.HasValue || !c.Answer.Output.HasValue || c.Answer.Input < c.BodyTokens) ||
                (TextTarget(left.Model) != right.Model && TextTarget(right.Model) != left.Model)) return "";
            var before = left.Answer;
            var after = right.Answer;
            long change = before.Input.Value-after.Input.Value;
            return "同一发送正文、同名型号，均已验收。服务输入 " + N(before.Input) + " → " + N(after.Input) +
                " Token，" + (change == 0 ? "持平" : (change > 0 ? "减少 " : "增加 ") + N(Math.Abs(change))) +
                "。缓存 " + N(before.Cached) + " → " + N(after.Cached) + "，未缓存 " + N(before.FreshInput) +
                " → " + N(after.FreshInput) + "。横线表示未知。账号与缓存状态可能不同，无法归因或折算费用。";
        }
        static string InputDifference(Call call) {
            if (!call.BodyTokens.HasValue) return "";
            string label = "正文估算约 " + N(call.BodyTokens) + " Token（o200k_base）。";
            var a = call.Answer;
            if (a == null || !a.Input.HasValue || !a.Tokens.HasValue ||
                (call.Model != "codex/" + SampleModel && call.Model != ChatPrefix + SampleModel) ||
                !ReportedModelMatches(call) || a.Input < call.BodyTokens) return label;
            return label + "服务输入与正文相差约 " + N(a.Input-call.BodyTokens) +
                " Token。可能含基础指令、协议和估算误差，缓存已包含在输入内。";
        }
    }
}
