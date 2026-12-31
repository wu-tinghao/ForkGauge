using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ForkGauge {
    partial class Desk {
        const string MixedSample = "独立任务\n去除每行首尾空白，再删除空行并去重\n 设计 \n\n开发\n设计\n---\n" +
            "CSV 转 Markdown 表格\n事项,进度\n初稿,已交\n复核,待办\n---\n" + ThinkingTask;
        const string CompactBoundary = "只处理所给文本，禁用工具、读写文件和外发，不虚构。直接交付。";
        sealed class BatchPlan {
            public readonly List<string> Done = new List<string>();
            public readonly List<string> KeptInputs = new List<string>();
            public readonly List<string> Remaining = new List<string>();
            public readonly List<int> Positions = new List<int>();
            public int KeptChars;
            public bool Share, JoinedAtPreview;
            public string Block = "";
            public bool Separate { get { return !Share && Remaining.Count > 1; } }
            public string LocalText { get { return String.Join("\n\n",Done); } }
            public string ModelText {
                get {
                    if (Remaining.Count == 1) return Remaining[0];
                    return String.Join("\n\n", Remaining.Select((text,i) => "第 " + Positions[i] + " 项\n" + text));
                }
            }
            public string Summary {
                get {
                    if (Block != "") return Block;
                    if (Remaining.Count == 0) return "全部 " + N(Done.Count) + " 项由本机规则完成，0 Token。";
                    return "本机完成 " + N(Done.Count) + " 项，" + N(KeptChars) + " 字符留在本机。剩余 " +
                        N(Remaining.Count) + " 项" + (Separate ? "分别预览，材料相互隔离。" :
                        Remaining.Count > 1 ? "共用一次请求，材料会一起发送。" : "单独预览。");
                }
            }
        }
        // Never infer permission to share across items from blank lines.
        // The local inputs/outputs are excluded from all follow-up requests.
        static BatchPlan Partition(string raw) {
            if (String.IsNullOrEmpty(raw)) return null;
            if (raw.Length > PromptLimit) return new BatchPlan { Block = "请将任务缩短到 48,000 字符以内。" };
            var text = raw.Replace("\r\n","\n").Replace('\r','\n');
            var lines = text.TrimStart().Split(new[] {'\n'}, 2);
            string header = lines[0].Trim().TrimEnd('：',':','。');
            if (!header.StartsWith("独立任务",StringComparison.Ordinal) && header != "分别处理以下独立任务") return null;
            var plan = new BatchPlan();
            plan.Share = header == "独立任务（允许合并）" || header == "独立任务(允许合并)";
            if (lines.Length != 2 || (!plan.Share && header != "独立任务" && header != "分别处理以下独立任务")) {
                plan.Block = "首行写“独立任务”，用单独一行 --- 分隔各项。没有发送内容。";
                return plan;
            }
            var parts = Regex.Split(lines[1],@"(?m)^[ \t]*---[ \t]*$");
            if (parts.Length < 2 || parts.Length > 8 || parts.Any(String.IsNullOrWhiteSpace)) {
                plan.Block = "请用单独一行 --- 分隔 2 至 8 项独立任务，每项都要有内容。";
                return plan;
            }
            if (raw.Length > PromptLimit || Secret.IsMatch(text) || Mask(text) != text || text.Contains("〔疑似敏感行已隐藏〕")) {
                plan.Block = "分项内容过长或含疑似敏感行。请精简、脱敏后再处理。";
                return plan;
            }
            int size = 0;
            for (int i = 0; i < parts.Length; i++) {
                string part = parts[i].Trim('\n');
                if (Regex.IsMatch(part,@"上[述文]|上[一个]项|上一|前一[项条]|前[两二]项|第[一二三四五六七八1-8]\s*[项条]|[其另]他任务|前者|本批|合并以上|依赖|基于前|接着|独立任务|\b(previous|above|depends on|other task|task [1-8])\b",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) {
                    plan.Block = "这些内容可能互相依赖。请核对分项，或改成一个完整任务后再预览。";
                    return plan;
                }
                string reason;
                string answer = RuleResult(part,out reason);
                if (answer != null) {
                    plan.Done.Add("第 " + (i+1) + " 项 · 本机\n" + answer);
                    plan.KeptInputs.Add(part);
                    plan.KeptChars += part.Length;
                    size += answer.Length;
                } else {
                    if (LocalIntent(part)) {
                        plan.Block = "第 " + (i+1) + " 项没有可靠的本机结果。请检查本机限定条件、列名或数据格式。";
                        return plan;
                    }
                    plan.Remaining.Add(part);
                    plan.Positions.Add(i+1);
                }
            }
            if (size > 99000) plan.Block = "本机结果过长，请减少分项。";
            if (plan.Separate && plan.Remaining.Count > 2)
                plan.Block = "最多同时隔离两项模型任务。请分批处理，或在允许共享材料时将首行改为“独立任务（允许合并）”。";
            return plan;
        }
        static bool LocalIntent(string text) {
            return Regex.IsMatch(text,@"^\s*(?:请帮我|帮我|请)?(?:仅本机|只在本机|不外发|不得外发|禁止外发|本机处理|本地处理|只在本地|仅本地|(?:CSV|TSV)\s*(?:转|提取列))",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
        static bool CoversItems(int[] positions, string answer) {
            if (positions == null || positions.Length == 0 || String.IsNullOrWhiteSpace(answer)) return false;
            var headers = Regex.Matches(answer,@"(?m)^[ \t#*>•-]*第[ \t]*(\d+)[ \t]*项");
            if (headers.Count != positions.Length) return false;
            var needed = new HashSet<string>(positions.Select(i => i.ToString()));
            for (int i = 0; i < headers.Count; i++) {
                var header = headers[i];
                int start = header.Index + header.Length;
                int end = i+1 < headers.Count ? headers[i+1].Index : answer.Length;
                if (!needed.Remove(header.Groups[1].Value) ||
                    !Regex.IsMatch(answer.Substring(start,end-start),@"[\p{L}\p{N}\p{So}]")) return false;
            }
            return needed.Count == 0;
        }
        static bool CanJoinPair(BatchPlan batch, List<Call> calls) {
            return batch != null && batch.Separate && calls.Count == 2 && batch.Remaining.Count == 2 &&
                calls[0].Model == calls[1].Model && calls[0].OriginalModel == calls[1].OriginalModel;
        }
        // Sharing is a one-preview grant. Keep the exact chosen model and the
        // positions of all local items, never their inputs or outputs.
        void ChangeSharing() {
            if (pendingBatch == null || pendingCalls == null || pendingKind != "new" || directJob != null ||
                (!pendingBatch.JoinedAtPreview && !CanJoinPair(pendingBatch,pendingCalls))) return;
            var chosen = pendingCalls[0];
            var batch = pendingBatch;
            batch.Share = batch.JoinedAtPreview = !batch.JoinedAtPreview;
            var next = BatchCalls(batch);
            if (next.Any(c => c.Prompt.Length > PromptLimit)) {
                batch.Share = batch.JoinedAtPreview = !batch.JoinedAtPreview;
                Fail("合并内容超过长度限制，请保留隔离或缩短原文。");
                return;
            }
            foreach (var c in next) { c.Model = chosen.Model; c.OriginalModel = chosen.OriginalModel; }
            pendingTask = batch.ModelText;
            pendingCalls = next;
            bodyMeter = null;
            RefreshDirect();
            if (!compactInstall && provider != Provider.Local) MeasurePreview(next);
        }
        List<Call> BatchCalls(BatchPlan batch) {
            var calls = new List<Call>();
            if (batch.Separate) {
                for (int i = 0; i < batch.Remaining.Count; i++) {
                    string part = batch.Remaining[i];
                    calls.Add(new Call { Role = "第 " + batch.Positions[i] + " 项", Model = PreferredModel(part,false),
                        Prompt = CompactBoundary + "\n\n" + part });
                }
            } else {
                string body = batch.ModelText;
                string prefix = batch.Remaining.Count > 1 ? "各项独立，每项另起一行，以原编号“第 N 项”开头。" : "";
                calls.Add(new Call { Role = batch.Remaining.Count > 1 ? "合并处理" : "第 " + batch.Positions[0] + " 项",
                    Model = PreferredModel(body,false), Prompt = CompactBoundary + prefix + "\n\n" + body });
            }
            return calls;
        }
    }
}
