// Reflection-only adapter for comparing two trusted local desktop builds.
// No window, settings, discovery, subprocesses, providers or network I/O.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;

class CheckWorkflow {
    delegate string Rule(string input, out string note);

    [STAThread]
    static void Main(string[] args) {
        Console.InputEncoding = Console.OutputEncoding = new UTF8Encoding(false);
        var json = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
        var tests = json.Deserialize<string[]>(Console.In.ReadToEnd());
        var type = Assembly.LoadFrom(Path.GetFullPath(args[0])).GetType("ForkGauge.Desk", true);
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        var method = type.GetMethod("RuleResult",flags);
        var run = (Rule)Delegate.CreateDelegate(typeof(Rule), method);
        var plan = type.GetMethod("Partition",flags);
        var report = new List<object>();
        foreach (string task in tests) {
            if (task.Length > 48000) throw new Exception("Input exceeds desktop limit");
            string note;
            var result = run(task,out note);
            var times = new double[31];
            for (int i = 0; i < times.Length; i++) {
                var clock = Stopwatch.StartNew();
                string current = run(task,out note);
                clock.Stop();
                if (result != current) throw new Exception("Nondeterministic result");
                times[i] = clock.Elapsed.TotalMilliseconds;
            }
            Array.Sort(times);
            object routing = null;
            if (plan != null) {
                var batch = plan.Invoke(null, new object[] {task});
                if (batch != null) {
                    var t = batch.GetType();
                    routing = new {
                        block = (string)t.GetField("Block").GetValue(batch),
                        kept = (int)t.GetField("KeptChars").GetValue(batch),
                        local = ((List<string>)t.GetField("Done").GetValue(batch)).Count,
                        remainder = (List<string>)t.GetField("Remaining").GetValue(batch),
                        shared = (bool)t.GetField("Share").GetValue(batch)
                    };
                }
            }
            report.Add(new { result, routing, p50 = times[15], p95 = times[29] });
        }
        Console.WriteLine(json.Serialize(report));
    }
}
