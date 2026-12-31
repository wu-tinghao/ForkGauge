using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.VisualBasic.FileIO;

namespace ForkGauge {
    partial class Desk {
        // Interpret only the first line. Apply every operation, in order,
        // or decline the entire transformation. Data never becomes a path.
        static string TransformLines(string command, string data, out string reason) {
            reason = "";
            if (command.Length > 120) return null;
            command = Regex.Replace(command, @"^(?:请帮我|帮我|请)", "");
            var table = Regex.Match(command,
                @"^(?<kind>CSV|TSV)\s*(?:(?:转为?|转换成|转换为)\s*(?<to>Markdown\s*表格|JSON(?:数组)?)|提取列[：:]\s*(?<column>[^,，:：\t]{1,60}))$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (table.Success) return TableResult(table, data, out reason);
            if (command == "精简日志") return Condense(data,out reason);
            var rows = data.Split('\n');
            int before = rows.Length;
            string[] steps = Regex.Split(command,@"\s*(?:[，,]?(?:并且|然后|再|并)|，|,|→)\s*");
            if (steps.Length > 4) return null;
            for (int index = 0; index < steps.Length; index++) {
                string step = steps[index];
                bool last = index == steps.Length - 1;
                switch (step) {
                    case "逐行去重": case "按行去重": case "去重": case "删除重复行": case "去除重复行":
                        var seen = new HashSet<string>(StringComparer.Ordinal);
                        rows = rows.Where(seen.Add).ToArray();
                        break;
                    case "删除空行": case "去掉空行": case "去除空行": case "删除空白行": case "去除空白行":
                        rows = rows.Where(row => !String.IsNullOrWhiteSpace(row)).ToArray();
                        break;
                    case "去除每行首尾空白": case "去掉每行首尾空白": case "每行去除首尾空白":
                        rows = rows.Select(row => row.Trim()).ToArray();
                        break;
                    case "去除每行首尾空格": case "去掉每行首尾空格":
                        rows = rows.Select(row => row.Trim(' ')).ToArray();
                        break;
                    case "反转行序": case "颠倒行序":
                        Array.Reverse(rows);
                        break;
                    case "按字符编码升序排序": case "按字符编码降序排序":
                        Array.Sort(rows,StringComparer.Ordinal);
                        if (step.Contains("降序")) Array.Reverse(rows);
                        break;
                    case "添加行号": case "逐行编号": case "加行号":
                        if (!last) return null;
                        rows = rows.Select((row,i) => (i+1) + ". " + row).ToArray();
                        break;
                    case "统计行数": case "统计非空行数":
                        if (!last) return null;
                        rows = new[] { N(rows.Count(row => step == "统计行数" || !String.IsNullOrWhiteSpace(row))) + " 行" };
                        break;
                    case "统计每行出现次数": case "按行统计频次": case "提取重复行":
                        if (!last) return null;
                        var groups = rows.GroupBy(row => row,StringComparer.Ordinal);
                        rows = step == "提取重复行" ? groups.Where(g => g.Count() > 1).Select(g => g.Key).ToArray() :
                            groups.Select(g => g.Count() + "\t" + g.Key).ToArray();
                        reason = "按首次出现顺序，区分大小写和空白。" + (step == "提取重复行" ? "重复行只列一次。" : "左列为次数。");
                        break;
                    case "提取错误和警告行": case "提取报错和警告行":
                        if (!last) return null;
                        rows = rows.Where(row => Important.IsMatch(row) && !PassingTest.IsMatch(row) && !TestSummary.IsMatch(row)).ToArray();
                        reason = "按错误和警告关键词筛选原行，可能漏掉无标识的异常。";
                        break;
                    default: return null;
                }
            }
            string result = String.Join("\n", rows);
            if (String.IsNullOrWhiteSpace(result) || result.Length > 100000) return null;
            reason = "按顺序完成" + String.Join("、",steps) + "。原文 " + N(before) + " 行。" + reason;
            return result;
        }

        static string MarkdownCell(string value) {
            string safe = value.Replace("&","&amp;").Replace("<","&lt;").Replace(">","&gt;");
            safe = Regex.Replace(safe,@"[\\|\x60*_\[\]~]", m => "\\" + m.Value);
            return safe.Replace("\r\n","\n").Replace('\r','\n').Replace("\n","<br>");
        }
        static string TableResult(Match command, string data, out string reason) {
            reason = "";
            bool csv = command.Groups["kind"].Value.Equals("CSV",StringComparison.OrdinalIgnoreCase);
            if (Regex.IsMatch(data,@"(?m)^[ \t]*$") || data.Contains("\0")) return null;
            var records = new List<string[]>();
            try {
                using (var reader = new TextFieldParser(new StringReader(data))) {
                    reader.SetDelimiters(csv ? "," : "\t");
                    reader.TrimWhiteSpace = false;
                    reader.HasFieldsEnclosedInQuotes = true;
                    while (!reader.EndOfData) {
                        var fields = reader.ReadFields();
                        if (fields == null || fields.Length < 2 || fields.Length > 64 || records.Count > 1000 ||
                            (records.Count > 0 && fields.Length != records[0].Length)) return null;
                        records.Add(fields);
                    }
                }
            } catch (MalformedLineException) { return null; }
            if (records.Count < 2) return null;
            var header = records[0];
            if (header.Any(s => String.IsNullOrWhiteSpace(s) || s.Contains("\n") || s.Contains("\r")) ||
                header.Distinct(StringComparer.Ordinal).Count() != header.Length) return null;
            string result;
            string column = command.Groups["column"].Value;
            if (column != "") {
                int index = Array.IndexOf(header,column);
                if (index < 0) return null;
                var cells = records.Skip(1).Select(record => record[index]).ToArray();
                if (cells.Any(s => String.IsNullOrWhiteSpace(s) || s.Contains("\n") || s.Contains("\r"))) return null;
                result = String.Join("\n",cells);
                reason = "提取「" + column + "」列，不含表头，保留原顺序。";
            } else if (command.Groups["to"].Value.StartsWith("JSON",StringComparison.OrdinalIgnoreCase)) {
                if (header.Any(s => s.Length > 120 || s == "__type" || s == "__proto__") ||
                    (long)header.Sum(s => s.Length + 6) * (records.Count-1) > 100000) return null;
                var items = records.Skip(1).Select(row => header.Select((key,i) => new { key, value = row[i] })
                    .ToDictionary(kv => kv.key,kv => kv.value,StringComparer.Ordinal));
                result = new JavaScriptSerializer().Serialize(items);
                reason = "首行作为字段名。所有值保留为字符串，包括前导零和空字段。";
            } else {
                var output = new StringBuilder();
                for (int i = 0; i < records.Count; i++) {
                    if (i == 1) output.Append("| " + String.Join(" | ",Enumerable.Repeat("---",header.Length)) + " |\n");
                    output.Append("| " + String.Join(" | ",records[i].Select(MarkdownCell)) + " |\n");
                }
                result = output.ToString().TrimEnd('\n');
                reason = "首行作为表头，单元格内的换行用 <br> 表示。";
            }
            if (result.Length > 100000) return null;
            reason += N(records.Count-1) + " 条记录，原表 " + N(header.Length) + " 列。";
            return result;
        }
    }
}
