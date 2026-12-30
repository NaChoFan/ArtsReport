using System.Text.RegularExpressions;
using System.Xml.Linq;
using ArtsReport.Core;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>识别按字段前缀分组、用复选框增删展开键并刷新的声明。不执行用户脚本。</summary>
    private static void ProjectGroupToggle(XElement root, string script)
    {
        if (script.Length is 0 or > 16384 || !script.Contains("Report.Refresh()", StringComparison.Ordinal)) return;
        string code = Regex.Replace(script, @"(?m)^\s*//[^\r\n]*|\s+", "", RegexOptions.NonBacktracking);
        foreach (var group in root.Elements("ReportPage").Elements("GroupHeaderBand"))
        {
            var expression = (string?)group.Attribute("Condition");
            var data = group.Element("DataBand");
            var footer = group.Element("GroupFooterBand");
            var check = group.Element("CheckBoxObject");
            if (check is null || data is null || footer is null || expression is null ||
                (string?)check.Attribute("Hyperlink.Kind") != "Custom" ||
                (string?)check.Attribute("Hyperlink.Expression") != expression ||
                (string?)data.Attribute("Visible") != "false" || (string?)footer.Attribute("Visible") != "false" ||
                check.Attribute("ArtsReport.DetailBand") != null || check.Attribute("ArtsReport.DetailKey") != null) continue;
            var match = Regex.Match(expression, @"^\[(\w+)\.(\w+)\]\.Substring\(0,\s*([1-9]\d{0,3})\)$", RegexOptions.NonBacktracking);
            if (!match.Success || match.Groups[1].Value != (string?)data.Attribute("DataSource")) continue;
            var before = (string?)group.Attribute("BeforePrintEvent");
            var click = (string?)check.Attribute("ClickEvent");
            if (string.IsNullOrEmpty(before) || string.IsNullOrEmpty(click)) continue;
            string binding = "Report.GetColumnValue(\"" + match.Groups[1].Value + "." + match.Groups[2].Value +
                "\")).Substring(0," + match.Groups[3].Value + ")";
            if (!code.Contains("void" + before + "(objectsender,EventArgse){", StringComparison.Ordinal) ||
                !code.Contains("void" + click + "(objectsender,EventArgse){", StringComparison.Ordinal) ||
                !code.Contains(binding, StringComparison.Ordinal) ||
                !code.Contains(data.Attribute("Name")?.Value + ".Visible=", StringComparison.Ordinal) ||
                !code.Contains(footer.Attribute("Name")?.Value + ".Visible=", StringComparison.Ordinal) ||
                !code.Contains(check.Attribute("Name")?.Value + ".Checked=!", StringComparison.Ordinal) ||
                !code.Contains("(senderasCheckBoxObject).Hyperlink.Value", StringComparison.Ordinal) ||
                !code.Contains(".Remove(", StringComparison.Ordinal) || !code.Contains(".Add(", StringComparison.Ordinal)) continue;
            check.SetAttributeValue("ArtsReport.DetailBand", (string?)data.Attribute("Name"));
            check.SetAttributeValue("ArtsReport.DetailKey", expression);
        }
    }

    /// <summary>只把完整的键集合切换、逐行控制明细及输入启用三段声明映射到内置行为。保留脚本原文，不编译或执行。</summary>
    /// <param name="root">当前导入使用的 XML 副本，事件、链接和带的所属关系必须全部吻合。</param>
    /// <param name="report">已经读入数据源及关系的报表，尚未创建页面对象。</param>
    private static void ProjectDetailToggle(XElement root, ReportDocument report)
    {
        if (report.ScriptCode.Length is 0 or > 16384 || !report.ScriptCode.Contains("Hashtable", StringComparison.Ordinal) ||
            !report.ScriptCode.Contains("CheckBoxObject", StringComparison.Ordinal) ||
            (string?)root.Attribute("ScriptLanguage") is not (null or "CSharp") || root.Elements("ScriptText").Count() != 1 ||
            root.Attribute("ScriptText") is not null) return;
        const RegexOptions rules = RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;
        // 仅跳过整行注释；字符串始终按完整词元处理，空白差异不会把两个标识符合并成一个。
        string code = string.Join(' ', Regex.Matches(report.ScriptCode, """(?m)^[ \t]*//[^\r\n]*|"[^"\\\r\n]*"|[a-zA-Z_]\w*|\S""", rules)
            .Select(token => token.Value).Where(value => !value.TrimStart().StartsWith("//", StringComparison.Ordinal)));
        const string pattern = """
            \A(?:using \w+(?: \. \w+)* ; )*namespace FastReport \{ public class ReportScript \{
            private Hashtable (?<set>\w+) = new Hashtable \( \) ;
            private void (?<click>\w+) \( object sender , EventArgs e \) \{
            int (?<id>\w+) = int \. Parse \( \( sender as CheckBoxObject \) \. Hyperlink \. Value \) ;
            if \( (?<test>\w+) \. ContainsKey \( (?<lookup>\w+) \) \)
            (?<remove>\w+) \. Remove \( (?<removed>\w+) \) ;
            else (?<add>\w+) \[ (?<added>\w+) \] = 1 ;
            Report \. Refresh \( \) ; \}
            private void (?<before>\w+) \( object sender , EventArgs e \) \{
            int (?<key>\w+) = \( \( Int32 \) Report \. GetColumnValue \( "(?<column>[^"\\\r\n]+)" \) \) ;
            bool (?<visible>\w+) = (?<read>\w+) \. ContainsKey \( (?<check>\w+) \) ;
            (?<toggle>\w+) \. Checked = ! (?<symbol>\w+) ;
            (?<detail>\w+) \. Visible = (?<body>\w+) ;
            (?<header>\w+) \. Header \. Visible = (?<head>\w+) ;
            (?<footer>\w+) \. Footer \. Visible = (?<foot>\w+) ; \}
            private void (?<change>\w+) \( object sender , EventArgs e \) \{
            (?<target>\w+) \. Enabled = (?<source>\w+) \. Checked ; \} \} \}\z
            """;
        // .NET 8 的非回溯自动机最多容纳 1000 个状态；完整的三段语法超过该限制。
        // 词法分析仍采用线性匹配，语法只匹配受限长度的整串，且每个重复项都有确定的词元边界。
        Match parsed;
        try
        {
            parsed = Regex.Match(code, pattern.ReplaceLineEndings(" "), RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        }
        catch (RegexMatchTimeoutException) { return; }
        if (!parsed.Success) return;
        string Name(string key) => parsed.Groups[key].Value;
        bool Same(string key, params string[] references) => references.All(value => Name(value) == Name(key));
        if (!Same("set", "test", "remove", "add", "read") || !Same("id", "lookup", "removed", "added") ||
            !Same("key", "check") || !Same("visible", "symbol", "body", "head", "foot") || !Same("detail", "header", "footer") ||
            Name("visible") == Name("key") || Name("set") == Name("key") || Name("set") == Name("id")) return;

        var members = root.Elements("ReportPage").Concat(root.Elements("DialogPage")).SelectMany(page => page.Descendants())
            .ToLookup(element => (string?)element.Attribute("Name") ?? string.Empty, StringComparer.Ordinal);
        XElement? Member(string key) => members[Name(key)].Count() == 1 ? members[Name(key)].First() : null;
        if (Member("toggle") is not { } toggle || toggle.Name != "CheckBoxObject" || toggle.Parent is not { } master ||
            master.Name != "DataBand" || (string?)master.Attribute("BeforePrintEvent") != Name("before") ||
            (string?)toggle.Attribute("ClickEvent") != Name("click") ||
            Member("detail") is not { } detail || detail.Name != "DataBand" || detail.Parent != master ||
            detail.Element("DataHeaderBand") is null || detail.Element("DataFooterBand") is null ||
            Member("source") is not { } check || !IsSimpleDialogCheck(check) || check.Parent?.Name != "DialogPage" ||
            check.Attribute("CheckedChangedEvent") is not { } handler || handler.Value != Name("change") ||
            Member("target") is not { } target || target.Name != "CheckedListBoxControl" || target.Parent != check.Parent ||
            check.Attribute("DetailControl")?.Value != Name("target")) return;
        var relations = report.DataRelations.Where(item => item.Enabled &&
            item.ParentDataSourceName == (string?)master.Attribute("DataSource") &&
            item.ChildDataSourceName == (string?)detail.Attribute("DataSource") &&
            (detail.Attribute("Relation") is null || item.Name == (string?)detail.Attribute("Relation"))).Take(2).ToArray();
        if (relations is not [var relation] || relation.ParentColumns.IndexOfAny([',', ';']) >= 0 ||
            !HasComboField(report.FindDataSource(relation.ParentDataSourceName), relation.ParentColumns) ||
            !HasComboField(report.FindDataSource(relation.ChildDataSourceName), relation.ChildColumns) ||
            Name("column") != relation.ChildDataSourceName + "." + relation.ChildColumns ||
            (string?)toggle.Attribute("Hyperlink.Kind") != "Custom" ||
            (string?)toggle.Attribute("Hyperlink.Expression") != $"[{relation.ParentDataSourceName}.{relation.ParentColumns}]" ||
            toggle.Attribute("ArtsReport.DetailBand") is { } band && band.Value != Name("detail") ||
            toggle.Attribute("ArtsReport.DetailKey") is { } key && key.Value != relation.ParentColumns ||
            target.Attribute("ArtsReport.EnableWhen") is { } condition && condition.Value != Name("source") + ".Checked") return;

        toggle.SetAttributeValue("ArtsReport.DetailBand", Name("detail"));
        toggle.SetAttributeValue("ArtsReport.DetailKey", relation.ParentColumns);
        target.SetAttributeValue("ArtsReport.EnableWhen", Name("source") + ".Checked");
        handler.AddAnnotation(report);
    }
}
