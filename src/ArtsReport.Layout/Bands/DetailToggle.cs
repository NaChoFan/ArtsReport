using System.Globalization;
using System.Text.RegularExpressions;
using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>同一主记录的展开状态同时决定明细计划与复选框符号，不依赖脚本和组件共享状态。</summary>
internal static class DetailToggle
{
    private static readonly Regex PrefixKey = new(
        @"^\[[^\[\].]+\.(?<field>[^\[\].]+)\]\.Substring\(0,\s*(?<length>[1-9]\d{0,3})\)$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    /// <summary>仅允许单层分组用与分组条件一致的键控制本组数据和组尾。</summary>
    internal static CheckBoxObject? FindGroupToggle(ReportPage page, ReportBand data)
    {
        if (data.Kind != ReportBandKind.Data || string.IsNullOrEmpty(data.Name)) return null;
        var headers = page.Bands.Where(b => b.Kind == ReportBandKind.GroupHeader).Take(2).ToArray();
        if (headers.Length != 1 || !headers[0].Visible || string.IsNullOrWhiteSpace(headers[0].GroupExpression))
            return null;
        var header = headers[0];
        return header.Components.OfType<CheckBoxObject>().FirstOrDefault(check =>
            check.IsVisible && check.DetailBandName == data.Name && check.DetailKeyField == header.GroupExpression
            && PrefixKey.IsMatch(header.GroupExpression!));
    }

    /// <summary>将主行字段按固定区域转换为键，保持字符串的大小写和前导零。</summary>
    /// <param name="toggle">声明明细带与键字段的复选框。</param>
    /// <param name="row">当次排版的主记录，空白版式可为空。</param>
    /// <returns>可用于匹配输入的键，无值时不开放交互。</returns>
    internal static string? ReadKey(CheckBoxObject toggle, ReportDataRow? row)
    {
        if (string.IsNullOrWhiteSpace(toggle.DetailBandName) || string.IsNullOrWhiteSpace(toggle.DetailKeyField) || row is null)
            return null;
        var prefix = PrefixKey.Match(toggle.DetailKeyField);
        string field = prefix.Success ? prefix.Groups["field"].Value : toggle.DetailKeyField;
        if (!row.TryGet(field, out var raw) || raw is null or DBNull) return null;
        var key = Convert.ToString(raw, CultureInfo.InvariantCulture);
        if (prefix.Success && !string.IsNullOrEmpty(key))
            return key[..Math.Min(key.Length, int.Parse(prefix.Groups["length"].Value, CultureInfo.InvariantCulture))];
        return string.IsNullOrEmpty(key) ? null : key;
    }

    /// <summary>读取指定复选框的展开键。宿主可用字符串数组，设计器可传入本次预览的只读集合。</summary>
    /// <param name="context">各次准备相互隔离的参数上下文。</param>
    /// <param name="toggle">控制当前从带的直接父带复选框。</param>
    /// <param name="key">当前主记录唯一键。</param>
    /// <returns>键明确进入本次展开选择时为真，默认全部折叠。</returns>
    internal static bool IsExpanded(ReportExecutionContext context, CheckBoxObject toggle, string? key)
    {
        if (key is null) return false;
        return context.Parameters.Get(toggle.Name + ".ExpandedKeys") switch
        {
            null => false,
            string value => value == key,
            string[] values => values.Contains(key, StringComparer.Ordinal),
            IReadOnlySet<string> values => values.Contains(key),
            _ => throw new ReportLayoutException($"复选框 {toggle.Name} 的展开键应为文本或文本数组。"),
        };
    }
}
