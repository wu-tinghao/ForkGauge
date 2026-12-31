using System;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Threading;

namespace ForkGauge {
    partial class Desk {
        // A single user-pinned, already accepted text. No background sending,
        // database, fuzzy matching, prompt retention or cached usage receipts.
        sealed class ApprovedText {
            public string Key, Result, Model;
            public Provider Source;
            public Stopwatch Age = Stopwatch.StartNew();
        }
        ApprovedText approved;
        bool reuseOnly;
        readonly DispatcherTimer expiry = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) };
        int reuseCount;
        void ForgetAnswer() {
            approvedProject = null;
            expiry.Stop();
            approved = null;
        }
        bool HasAnswer() {
            if (approved != null && (approved.Age.Elapsed >= expiry.Interval || LocalOnly || !canMatch ||
                lastSource == "off" || secretBox.Password.Length != 0)) ForgetAnswer();
            return approved != null;
        }
        void ForgetAndRefresh() {
            ForgetAnswer();
            RefreshDirect();
        }
        static bool FixedText(string task) {
            // Positive allowlist of text transformations, not a general freshness detector.
            if (String.IsNullOrWhiteSpace(task) || Secret.IsMatch(task) || !PlainCopy(task)) return false;
            if (!Regex.IsMatch(task, @"^\s*(?:请(?:帮我)?|帮我)?(?:将|把|对)?[^\r\n]{0,24}?(?:翻译|译为|译成|润色|改写|转写|摘录|摘要|总结|整理|排版|校对|提取|精简)|^\s*(?:translate|rephrase|summari[sz]e|rewrite|proofread|extract)\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return false;
            return !Regex.IsMatch(task, @"最新|时效|现在|当前|刚刚|实时|今天|昨日|明天|本周|近期|重新|再来|再写|另一|复核|验证|检查事实|联网|上网|查询|搜索|行情|价格|随机|新版本|不同版本|多样|不可?复用|不要复用|不要缓存|禁止缓存|独立任务|上次|之前|日期时间|(?i:\b(?:latest|current|now|today|yesterday|tomorrow|fresh|again|another|new|live|verify|review|search|random|cache|reuse|previous)\b)",
                RegexOptions.CultureInvariant);
        }
        static bool PlainCopy(string s) {
            return !String.IsNullOrWhiteSpace(s) && !s.Contains("〔疑似敏感行已隐藏〕") &&
                Mask(s) == s.Replace("\r\n","\n").Replace('\r','\n');
        }
        // Lengths preserve field boundaries. Never normalize spaces, case or Unicode.
        string ApprovalKey(Call c) {
            if (!canMatch || LocalOnly || lastSource == "off" || secretBox.Password.Length != 0 ||
                !ViaMagpie(provider) || (provider == Provider.Magpie && port != "3425") ||
                textAccount != null || directMode > 1 || !catalog.Contains(c.Model) ||
                !(ChatModel(c.Model) || TextTarget(c.Model) != null) || !FixedText(directText) ||
                String.IsNullOrEmpty(c.Prompt) || !PlainCopy(c.Prompt)) return null;
            string payload = provider + "/" + directMode + "/" + c.Model.Length + ":" + c.Model +
                "/" + directText.Length + ":" + directText + c.Prompt;
            return TextStamp(payload);
        }
        readonly string stampScope = Guid.NewGuid().ToString("N");
        string TextStamp(string payload) {
            try {
                using (var hash = SHA256.Create())
                    return Convert.ToBase64String(hash.ComputeHash(new UTF8Encoding(false,true).GetBytes(stampScope + payload)));
            } catch (EncoderFallbackException) { return null; }
              catch (CryptographicException) { return null; }
        }
        bool CanKeepAnswer() {
            if (work == null || work.Local || !work.Accepted || work.Incomplete || work.Revisions != 0 ||
                work.Reviewed || work.PendingReview || work.Calls.Count != 1 || work.ModelItems != 0 ||
                !PlainCopy(work.Result) || Secret.IsMatch(work.Result) || !canMatch || LocalOnly ||
                lastSource == "off" || secretBox.Password.Length != 0) return false;
            var c = work.Calls[0];
            return c.ApprovalKey != null && c.Dispatched && c.Answer != null && c.Answer.Text == work.Result &&
                ReportedModelMatches(c);
        }
        void KeepAnswer() {
            if (!CanKeepAnswer()) return;
            ForgetAnswer();
            var c = work.Calls[0];
            approved = new ApprovedText { Key = c.ApprovalKey, Model = c.Model, Result = work.Result, Source = provider };
            approvedProject = work.Project;
            expiry.Start();
            RefreshDirect();
        }
        bool ExactAnswer(string kind, BatchPlan batch, System.Collections.Generic.List<Call> calls) {
            return kind == "new" && batch == null && calls != null && calls.Count == 1 && HasAnswer() &&
                approved.Source == provider && approved.Model == calls[0].Model && approved.Key == ApprovalKey(calls[0]);
        }
        bool PreviewApprovedOffline() {
            if (!HasAnswer() || !automatic || directMode != 1 || approved.Source != provider ||
                !catalog.Contains(mainModel) || !ViaMagpie(provider)) return false;
            var calls = PlanCalls(Mask(directText.Trim()), "new");
            if (!ExactAnswer("new",null,calls)) return false;
            // This preview is local. It is never eligible for ExecutePending:
            // a fresh send must rediscover the current provider and model first.
            pendingKind = "new";
            pendingCalls = calls;
            reuseOnly = true;
            RefreshDirect();
            return true;
        }
        void OfflineAnswerChoice() {
            Add(Note("仅检查了本窗口保存的同题答复，没有查询账号或模型。" +
                (HasAnswer() ? "上次使用 " + approved.Model + "。" : "答复已到期或取消保留。")));
            Add(Box(Editor("待复用的原任务",directText,130,0)));
            ShowAnswerPreview();
            Add(Row(Secondary("重新匹配并预览",async () => { CancelPreview(); await Discover(false); }),
                Pad(Secondary("返回修改",CancelPreview),8)));
        }
        void UseAnswer() {
            if (directJob != null || !ExactAnswer(pendingKind,pendingBatch,pendingCalls)) {
                RefreshDirect();
                return;
            }
            string result = approved.Result;
            string model = approved.Model;
            reuseOnly = false;
            pendingCalls = null;
            pendingTask = pendingKind = pendingNative = null;
            bodyMeter = null;
            autoNote = autoReason = "";
            reminder = null;
            changing = inspecting = comparing = false;
            // Reopening the same deliverable is not a second accepted output.
            reuseCount++;
            CreditReuse();
            work = new Work { Local = true, Reopened = true, Task = directText, ReviewTask = directText,
                Result = result, Source = model, Mode = "同题复用" };
            RefreshDirect();
        }
        void ShowApprovalChoice() {
            if (!CanKeepAnswer()) return;
            bool saved = HasAnswer() && approved.Key == work.Calls[0].ApprovalKey;
            Add(Box(Ends(Type(saved ? "本窗口短时保留这份答复。输入、模式、来源和模型完全一致时才提示复用。" :
                "若内容不随时间变化，可将这份已验收答复保留在本窗口 10 分钟，替换上次保留。不会写入文件。",13,Sub),
                saved ? Secondary("取消保留",ForgetAndRefresh) : Secondary("保留供同题复用",KeepAnswer))));
        }
        void ShowAnswerPreview() {
            if (!ExactAnswer(pendingKind,pendingBatch,pendingCalls)) return;
            Add(Box(Stack(Section("本窗口已有同题的验收结果","输入、发送正文、模式、来源和模型名相同。账号与时效需自行核对，复用不会重新推理。"),
                Row(ButtonFor("复用已验收结果，不发送",UseAnswer),Pad(Secondary("取消保留",ForgetAndRefresh),8)))));
        }
        void ShowReopened() {
            Add(Box(Stack(Section("已复用验收结果",work.Source + "    ·    本次 0 次模型请求，新增 0 Token。原用量只计一次。"),
                Editor("执行结果",work.Result,215,0), Row(CopyButton("复制结果",() => work.Result),
                    Pad(Secondary("带回原文编辑",() => NewDirect(work.Task)),8),Pad(Secondary("新任务",NewDirect),8)))));
        }
    }
}
