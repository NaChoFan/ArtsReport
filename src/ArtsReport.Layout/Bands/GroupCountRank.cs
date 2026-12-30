using System.Text.RegularExpressions;
using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>识别双遍分组计数声明，限定相同组键、同一张计数表及配套的组尾事件，不执行模板代码。</summary>
internal static class GroupCountRank
{
    private static readonly Regex Declaration = new(
        """\A(?:using[\w.]+;)*namespaceFastReport\{publicclassReportScript\{""" +
        """privateHashtable(?<map>\w+)=newHashtable\(\);privatevoid(?<event>\w+)\(object\w+,EventArgs\w+\)\{if\(Engine\.FirstPass\)\{""" +
        """string(?<key>\w+)=(?<read>\(\((?:String|string)\)Report\.GetColumnValue\("(?<column>[\w.]+)"\)\)\.Substring\(0,1\));""" +
        """int(?<count>\w+)=Report\.GetTotalValue\("(?<total>\w+)"\);\k<map>\.Add\(\k<key>,\k<count>\);\}\}""" +
        """privateobject(?<rank>\w+)\(\)\{if\(Engine\.FinalPass\)\{string(?<name>\w+)=\k<read>;return\k<map>\[\k<name>\];\}return0;\}\}\}\z""",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    /// <summary>匹配首个排序函数、字典计数器和首字母分组，未识别时保留常规字段排序。</summary>
    internal static bool Matches(ReportDocument? report, ReportBand data, ReportBand header, ReportBand? footer)
    {
        if (report is not { DoublePass: true, ScriptCode: { Length: > 0 and <= 16384 } source } ||
            footer is null || string.IsNullOrWhiteSpace(footer.BeforePrintEvent) ||
            header.GroupSortOrder != ReportSortDirection.None ||
            BandRowProcessor.GetEffectiveSorts(data).FirstOrDefault()?.Expression is not { } call ||
            !call.EndsWith("()", StringComparison.Ordinal)) return false;
        Match match;
        try
        {
            match = Declaration.Match(new string(source.Where(c => !char.IsWhiteSpace(c)).ToArray()));
        }
        catch (RegexMatchTimeoutException) { return false; }
        if (!match.Success || match.Groups["event"].Value != footer.BeforePrintEvent ||
            match.Groups["rank"].Value + "()" != call || string.IsNullOrWhiteSpace(data.DataSourceName)) return false;
        // 设计器保留限定名，普通 FRX 读取器将本行字段规范为 Fields。两者都必须属于当前数据带。
        string column = match.Groups["column"].Value;
        string prefix = data.DataSourceName + ".";
        if (!column.StartsWith(prefix, StringComparison.Ordinal) || column.Length == prefix.Length) return false;
        string local = "Fields." + column[prefix.Length..];
        if (header.GroupExpression != "[" + column + "].Substring(0,1)" &&
            header.GroupExpression != "[" + local + "].Substring(0,1)") return false;
        return BindsCount(report, data, footer, match.Groups["total"].Value);
    }

    /// <summary>只有按同一数据带累计、在本组尾重置且不带附加条件的计数才能由分组行数直接表示。</summary>
    internal static bool BindsCount(ReportDocument report, ReportBand data, ReportBand footer, string name)
        => report.Totals.Any(total => total.Name == name &&
            total.TotalType == ReportTotalKind.Count && total.EvaluatorBandName == data.Name &&
            total.PrintOnBandName == footer.Name && total.ResetAfterPrint && string.IsNullOrEmpty(total.Condition));
}
