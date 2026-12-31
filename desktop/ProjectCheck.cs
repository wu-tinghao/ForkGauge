#if PREVIEW
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Threading;

namespace ForkGauge {
    partial class Desk {
        void CheckPortfolio(string a,string b,string primary,string other,string screenshots,string fixtureRoot) {
            Environment.SetEnvironmentVariable("CODEX_THREAD_ID",null);
            var serializer = new JavaScriptSerializer();
            var input = new Action<string>(file => File.AppendAllText(file,serializer.Serialize(new {
                timestamp = DateTime.UtcNow.ToString("o"), type = "event_msg",
                payload = new { type = "user_message",message = "test-only-private-input" }
            }) + "\n"));
            var poll = new Action(()=>{ LiveTick(); AwaitTick(); liveTimer.Stop(); });
            var capture = new Action<string,int>((folder,index)=>{
                string dir = screenshots == null ? null : Path.Combine(screenshots,folder);
                if (dir != null) Directory.CreateDirectory(dir);
                RenderPage(index,dir,1110,810,fixtureRoot);
                RenderPage(index,null,880,535);
            });
            // Emulate an old single grant for B. A was revoked earlier and
            // must retain its counters without being silently re-enrolled.
            ClickTest("查找项目");
            string keyB = Str(Rows(projectPicker,"items").Single(r=>Str(r,"directory") == b),"key");
            var old = new { Version=1,Key=keyB,Directory=b,Paused=false,LocalItems=3,Characters=18,BodyTokens=11,
                Unmetered=0,Reuses=2,Joined=1 };
            var plain = Encoding.UTF8.GetBytes(serializer.Serialize(old));
            var bytes = System.Security.Cryptography.ProtectedData.Protect(plain,GrantPurpose,
                System.Security.Cryptography.DataProtectionScope.CurrentUser);
            string legacy = StorePath("Project-1.dat");
            File.WriteAllBytes(legacy,bytes);
            var secondText = File.ReadAllText(other).Replace(":800",":400").Replace(":850",":450");
            File.WriteAllText(other,secondText);
            input(primary);
            foreach (var box in Descendants(body).OfType<System.Windows.Controls.CheckBox>())
                box.IsChecked = true;
            capture("picker",5);
            if (chosenProjects.Count != 2 || grant != null || tracking || !Seen("已选 2 个新项目"))
                throw new Exception("Multi-select before consent");
            ClickTest("授权所选项目");
            AwaitTick(); liveTimer.Stop();
            if (!tracking || grant == null || grant.Directory != a || Number(projectStats,"total") != 850 ||
                grant.LocalItems != 1 || Allowed.Count() != 2 || Allowed.Single(p=>p.Directory==b).LocalItems != 3 ||
                Allowed.Any(p=>p.History.Count != 1) || !File.ReadAllBytes(legacy).SequenceEqual(bytes))
                throw new Exception("Multi-project startup and prior counters " + waiting + " / " + projectNote);
            var firstGrant = grant;
            var firstMatch = sessionKey;
            var snapshot = firstGrant.History.Single();
            var historyTest = new ProjectState();
            var data = new System.Collections.Generic.Dictionary<string,object> { {"total",210}, {"verified",1}, {"blocked",0} };
            if (!RecordDay(historyTest,data,"2026-01-01") || RecordDay(historyTest,data,"2026-01-01")) throw new Exception("History duplicate");
            data["total"]=350;
            RecordDay(historyTest,data,"2026-01-01");
            RecordDay(historyTest,data,"2026-01-02");
            data["total"]=70; data["blocked"]=1;
            if (RecordDay(historyTest,data,"2026-01-02")) throw new Exception("Incomplete history overwrote a good day");
            data["verified"]=0; data["blocked"]=0;
            if (RecordDay(historyTest,data,"2026-01-02")) throw new Exception("Missing session replaced a good day");
            historyTest.LocalItems=1;
            RecordDay(historyTest,null,"2026-01-03",true);
            if (historyTest.History.Count!=3 || historyTest.History[0].Total!=350 || historyTest.History[1].Total!=350 ||
                historyTest.History[2].Total.HasValue || historyTest.History[2].LocalItems!=1)
                throw new Exception("Day rollover or local-only history");
            if (snapshot.Total != 850 || RecordDay(firstGrant,new System.Collections.Generic.Dictionary<string,object>(),
                Today()) || firstGrant.History.Count != 1 || snapshot.Total != 850)
                throw new Exception("Missing or duplicated history");
            bool blocked = false;
            try { using (File.Open(StorePath("Projects-2.lock"),FileMode.Open,FileAccess.ReadWrite,FileShare.None)) {} }
            catch (IOException) { blocked = true; }
            if (!blocked) throw new Exception("More than one project writer");
            requestLimit="3";
            var sent = new Work();
            sent.Calls.Add(new Call { Dispatched=true });
            runs.Add(sent);
            reference=sample; schedule=sample; imported["example"]=sample; scopes["marker"]="other-project";
            approved=new ApprovedText { Key="first",Result="original",Model="mock" };
            approvedProject=grant;
            canMatch=true;
            LocalOnly=false;
            directText="尚未完成的本机输入";
            input(other);
            poll();
            if (grant != firstGrant || projectBasis != "deferred" || directText.Length == 0 ||
                sessionKey != firstMatch || Number(projectStats,"total") != 850)
                throw new Exception("Dirty input did not prevent a switch");
            directText="";
            poll();
            if (grant == firstGrant || grant.Directory != b || grant.LocalItems != 3 || Number(projectStats,"total") != 450 ||
                Rows(projectStats,"reports").Any() || firstMatch == sessionKey || sessionKey == null || approved != null ||
                reference != null || schedule != null || scopes.Count != 0 || imported.Count != 0 || canMatch || !LocalOnly ||
                requestLimit != "3" || RequestsUsed != 1 || runs.Count != 0 || Seen("test-only-private-input"))
                throw new Exception("Cross-project context or budget " + projectBasis);
            var secondGrant=grant;
            var yesterday=DateTime.Now.AddDays(-1).ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
            RecordDay(secondGrant,new System.Collections.Generic.Dictionary<string,object> { {"total",120}, {"verified",1} },yesterday);
            SaveProject();
            CreditLocalWork(new Work { Project=firstGrant,LocalItems=4,Local=true,Accepted=true,Task="stale" });
            if (firstGrant.LocalItems!=1 || secondGrant.LocalItems!=3) throw new Exception("Stale project credit");
            capture("active",5);
            ClickTest("项目详情");
            ClickTest("查看历史");
            if (!Seen(yesterday) || !Seen("120 Token")) throw new Exception("Previous day hidden");
            capture("portfolio",4);
            if (!Seen("450 Token") || !Seen("850 Token") || Seen("独立报告    ·"))
                throw new Exception("Missing history or stale reports");
            ClickTest("固定当前项目");
            AwaitTick(); liveTimer.Stop();
            input(primary);
            poll();
            if (grant != secondGrant || !book.Pinned || projectBasis != "manual") throw new Exception("Pin changed");
            StopLive(); ReleaseGrant(); grant=null; ResetProjectInputs(); RestoreProject(); AwaitTick(); liveTimer.Stop();
            if (grant == null || grant.Directory != b || !book.Pinned || grant.LocalItems != 3 || grant.History.Count != 2 ||
                grant.History.Single(d=>d.Day==yesterday).Total != 120)
                throw new Exception("Pin not restored");
            ShowPage(4);
            ClickTest("恢复自动切换");
            AwaitTick(); liveTimer.Stop();
            if (grant.Directory != a || grant.LocalItems != 1 || grant.History.Count != 1 || sessionKey != firstMatch ||
                Number(projectStats,"total") != 850 || Rows(projectStats,"reports").Count() != 5 || book.Pinned)
                throw new Exception("Resume automatic focus " + projectBasis + " " + waiting);
            var inactive=Allowed.Single(x=>x.Directory==b);
            RevokeProject(inactive);
            AwaitTick(); liveTimer.Stop();
            input(other);
            poll();
            if (Allowed.Count()!=1 || grant.Directory!=a || !tracking ||
                book.Items.Single(x=>x.Key==keyB).Directory!=null) throw new Exception("Individual revocation");
            ShowPage(4);
            ClickTest("添加项目");
            Descendants(body).OfType<System.Windows.Controls.CheckBox>().Single(x=>x.IsEnabled).IsChecked=true;
            ClickTest("加入所选项目");
            AwaitTick(); liveTimer.Stop();
            if (Allowed.Count()!=2 || Allowed.Single(x=>x.Directory==b).LocalItems!=3 ||
                !File.ReadAllBytes(legacy).SequenceEqual(bytes)) throw new Exception("Reauthorization doubled counters");
            ShowPage(4);
            ClickTest("全部撤销");
            RestoreProject();
            if (grant!=null || tracking || grantFile!=null || Allowed.Any() || book.Items.Count!=2 ||
                book.Items.Sum(x=>x.History.Count)!=3) throw new Exception("Revoke all lost counts or retained a grant");
            var badRoot=Path.Combine(Path.GetDirectoryName(legacy),"unreadable-test");
            Directory.CreateDirectory(Path.Combine(badRoot,"ForkGauge"));
            Environment.SetEnvironmentVariable("LOCALAPPDATA",badRoot);
            File.WriteAllBytes(ProjectPath(),new byte[] {1,2,3,4});
            RestoreProject();
            if (grant != null || tracking || grantFile != null || !File.ReadAllBytes(ProjectPath()).SequenceEqual(new byte[]{1,2,3,4}))
                throw new Exception("Corrupted book was opened or overwritten");
            Console.WriteLine("History: same-day replacement, incomplete day, rollover, local-only day, expanded dates, protected reload and corrupt store OK");
            Console.WriteLine("Multi-project: select once, same-name A-B-A, protected history, draft hold, request cap, isolated reports/credentials, single writer, pin/reopen, resume, individual revoke, regrant and legacy file OK");
        }
        // All tests use a unique local profile. Never inspect an existing grant,
        // user session, configured model or provider.
        void VerifyProjects(string screenshots) {
            string root = Path.Combine(Folder,"private","project-check-"+Guid.NewGuid().ToString("N"));
            string code = Environment.GetEnvironmentVariable("CODEX_HOME");
            string thread = Environment.GetEnvironmentVariable("CODEX_THREAD_ID");
            string local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            const string id = "00000000-0000-4000-8000-000000000001";
            const string another = "00000000-0000-4000-8000-000000000002";
            string dir = Path.Combine(root,"sessions");
            string a = Path.Combine(root,"first","reports-demo"), b = Path.Combine(root,"other","reports-demo");
            string archive = Path.Combine(root,"archived_sessions");
            foreach (var folder in new[]{dir,archive,a,b}) Directory.CreateDirectory(folder);
            var serializer = new JavaScriptSerializer();
            var usage = new { input_tokens = 800, cached_input_tokens = 200, output_tokens = 50, total_tokens = 850 };
            var rows = new object[] {
                new { type = "session_meta", payload = new { cwd = a, id } },
                new { type = "event_msg", payload = new { type = "user_message", message = "sensitive-fixture" } },
                new { type = "event_msg", payload = new { type = "token_count", info = new { last_token_usage = usage, total_token_usage = usage } } },
                new { type = "token_usage_record", payload = new { usage, thread_token_usage = usage, response_id = "project-example" } }
            };
            string text = String.Join("\n",rows.Select(r=>serializer.Serialize(r))) + "\n";
            string name = "rollout-2025-01-02T03-04-05-" + id + ".jsonl";
            File.WriteAllText(Path.Combine(dir,name),text);
            File.WriteAllText(Path.Combine(archive,name),text);
            string other = Path.Combine(dir,name.Replace(id,another));
            File.WriteAllText(other,text.Replace(id,another).Replace("first","other").Replace("project-example","other-example"));
            var named = Path.Combine(a,".forkgauge","reports");
            Directory.CreateDirectory(named);
            foreach (string source in new[] {"agent-office","ccusage","ccam","codeburn","token-harness"})
                File.Copy(Path.Combine(Folder,"examples",source+".json"),Path.Combine(named,source+".json"));
            try {
                Environment.SetEnvironmentVariable("CODEX_HOME",root);
                Environment.SetEnvironmentVariable("CODEX_THREAD_ID",id);
                Environment.SetEnvironmentVariable("LOCALAPPDATA",root);
                StopLive();
                ClearWork();
                ResetProjectInputs();
                RestoreProject();
                RenderPage(5,null,880,535);
                if (grant != null || tracking || File.Exists(ProjectPath())) throw new Exception("Unprompted grant");
                ClickTest("查找项目");
                RenderPage(5,null,880,535);
                if (projectPicker == null || Rows(projectPicker,"items").Count() != 2 || chosenProjects.Count != 1 || Seen("sensitive-fixture") ||
                    File.Exists(ProjectPath()) || tracking || !Seen(a)) throw new Exception("Picker scope");
                ClickTest("暂不关联");
                if (grant != null || File.Exists(ProjectPath())) throw new Exception("Grant on cancel");
                ClickTest("查找项目");
                ClickTest("授权所选项目");
                AwaitTick();
                liveTimer.Stop();
                if (grant == null || !tracking || grant.Directory != a || !LocalOnly || canMatch || !HasSession ||
                    Number(projectStats,"total") != 850 || Number(projectStats,"duplicates") != 1 ||
                    Rows(projectStats,"reports").Count() != 5 || Number(projectStats,"sessions") != 1)
                    throw new Exception("Initial scope "+waiting);
                var key = grant.Key;
                const string task = "逐行去重\n甲\n乙\n甲\n独立样本";
                EditorNamed("直接输入任务").Text = task;
                ClickTest("自动处理");
                if (work == null || !work.Local || grant.LocalItems != 0) throw new Exception("Unaccepted work counted");
                ClickTest("验收通过");
                CreditLocalWork(work);
                var until = DateTime.UtcNow.AddSeconds(12);
                while (grant.Unmetered > 0 && DateTime.UtcNow < until)
                    Dispatcher.Invoke(DispatcherPriority.Background,new Action(()=>{}));
                if (grant.LocalItems != 1 || grant.BodyTokens < 1 || grant.Characters != task.Length)
                    throw new Exception("Crediting accepted local work");
                string snapshots = screenshots == null ? null : Path.Combine(screenshots,"project");
                if (snapshots != null) Directory.CreateDirectory(snapshots);
                NewDirect();
                RenderPage(5,snapshots,1110,770,root);
                ClickTest("项目详情");
                RenderPage(4,snapshots,1110,850,root);
                if (!Seen("折叠副本 1") || !Seen("独立报告") || !Seen("ccusage") || Seen("sensitive-fixture"))
                    throw new Exception("Project details");
                RenderPage(4,null,880,535);
                StopLive();
                ReleaseGrant();
                var stored = Encoding.UTF8.GetString(File.ReadAllBytes(ProjectPath()));
                if (stored.Contains("reports-demo") || stored.Contains("独立样本") || stored.Contains(key) || stored.Contains(id))
                    throw new Exception("Unprotected data");
                grant = null;
                projectStats = null;
                RestoreProject();
                AwaitTick();
                liveTimer.Stop();
                if (grant == null || grant.Key != key || grant.LocalItems != 1 || grant.BodyTokens < 1 ||
                    !tracking || Number(projectStats,"total") != 850) throw new Exception("Failed to restore");
                ShowPage(4);
                ClickTest("暂停项目");
                if (tracking || monitor != null || !grant.Paused) throw new Exception("Pause");
                ReleaseGrant();
                grant = null;
                RestoreProject();
                if (tracking || grant == null || !grant.Paused) throw new Exception("Resumed after explicit pause");
                ShowPage(4);
                ClickTest("恢复项目");
                AwaitTick();
                liveTimer.Stop();
                if (!tracking || Number(projectStats,"total") != 850) throw new Exception("Resume");
                var stale = new Work { Project=grant, Local=true, LocalItems=1, Task="foreign", Accepted=true };
                Environment.SetEnvironmentVariable("CODEX_THREAD_ID",another);
                StartProject();
                AwaitTick();
                liveTimer.Stop();
                if (session != null || projectStats != null || waiting != "project-mismatch") throw new Exception("Foreign switch");
                CreditLocalWork(stale);
                if (grant.LocalItems != 1) throw new Exception("Attribution outside valid binding");
                ShowPage(4);
                ClickTest("撤销授权");
                RestoreProject();
                if (grant != null || tracking || grantFile != null || session != null || monitor != null || projectStats != null ||
                    Seen("本机处理 1 项") || Seen("850 Token") || Seen("独立报告    ·"))
                    throw new Exception("Revocation");
                Console.WriteLine("Projects: opt-in, scope, 5 named reports, archive dedup, local savings, protected restart, pause, resume, foreign thread and revoke OK");
                CheckPortfolio(a,b,Path.Combine(dir,name),other,screenshots,root);
            } finally {
                StopLive();
                ReleaseGrant();
                grant = null;
                ClearWork();
                ResetProjectInputs();
                Environment.SetEnvironmentVariable("LOCALAPPDATA",local);
                Environment.SetEnvironmentVariable("CODEX_HOME",code);
                Environment.SetEnvironmentVariable("CODEX_THREAD_ID",thread);
            }
        }
    }
}
#endif
