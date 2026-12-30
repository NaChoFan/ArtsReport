using System.Globalization;
using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>按带内的唯一键和父键建立森林。用显式栈前序遍历，避免深链消耗调用栈，也不改变原表及其记录。</summary>
internal static class BandHierarchy
{
    /// <summary>对筛选和稳定排序后的同表记录排出父子顺序，同时记录本轮排版使用的毫米偏移。</summary>
    /// <param name="band">已指定层级字段的数据带。</param>
    /// <param name="input">本次可见的记录。失去父行的记录作为分支根保留，兄弟顺序沿用原排序。</param>
    /// <param name="indents">每个可见对象相对带左边缘的偏移，用于分栏、续打和跨页重排。</param>
    /// <returns>各根依次展开的前序序列；重复键、空键及任意闭环都在输出之前报错。</returns>
    internal static List<ReportDataRow> Order(ReportBand band, IEnumerable<ReportDataRow> input,
        out Dictionary<ReportDataRow, double>? indents)
    {
        if (string.IsNullOrWhiteSpace(band.IdColumn) || string.IsNullOrWhiteSpace(band.ParentIdColumn))
            throw new ReportLayoutException($"数据带 {band.Name} 必须同时指定层级标识列和父标识列。");
        string idField = BandRowProcessor.NormalizeField(band.IdColumn, band.DataSourceName);
        string parentField = BandRowProcessor.NormalizeField(band.ParentIdColumn, band.DataSourceName);
        if (idField.Length == 0 || parentField.Length == 0 || string.Equals(idField, parentField, StringComparison.OrdinalIgnoreCase))
            throw new ReportLayoutException($"数据带 {band.Name} 的层级标识列和父标识列必须有效且不能相同。");
        if (band.Indent < 0 || !double.IsFinite(band.Indent))
            throw new ReportLayoutException($"数据带 {band.Name} 的层级缩进必须是有限非负数。");

        Dictionary<string, int> ids = new(StringComparer.Ordinal);
        List<(ReportDataRow Row, string? Parent)> rows = [];
        foreach (var row in input)
        {
            if (ReadKey(row.Get(idField)) is not { } id)
                throw new ReportLayoutException($"数据带 {band.Name} 的层级标识列 {idField} 缺失或为空。");
            if (!ids.TryAdd(id, rows.Count))
                throw new ReportLayoutException($"数据带 {band.Name} 的层级标识列 {idField} 存在重复键。");
            rows.Add((row, ReadKey(row.Get(parentField))));
        }

        // 逆序构造单向兄弟链，栈上先放后面的兄弟。无论父记录先后，最终读取顺序都与同一级输入一致。
        var children = new List<int>?[rows.Count];
        Stack<(int Index, int Depth)> pending = new();
        for (int i = rows.Count - 1; i >= 0; i--)
        {
            if (rows[i].Parent is { } parent && ids.TryGetValue(parent, out int index))
                (children[index] ??= []).Add(i);
            else pending.Push((i, 0));
        }
        indents = new(rows.Count);
        List<ReportDataRow> result = new(rows.Count);
        while (pending.TryPop(out var entry))
        {
            double offset = band.Indent * entry.Depth;
            if (!double.IsFinite(offset)) throw new ReportLayoutException($"数据带 {band.Name} 的层级缩进溢出。");
            var row = rows[entry.Index].Row;
            result.Add(row);
            indents.Add(row, offset);
            if (children[entry.Index] is { } siblings)
                foreach (int child in siblings) pending.Push((child, entry.Depth + 1));
        }
        // 唯一键保证每个节点最多一个父节点，无法从任何根到达的连通分量一定有环。
        if (result.Count != rows.Count) throw new ReportLayoutException($"数据带 {band.Name} 的层级父键存在循环引用。");
        if (band.MaxRows > 0 && band.MaxRows < result.Count) result.RemoveRange(band.MaxRows, result.Count - band.MaxRows);
        return result;
    }

    /// <summary>跨 JSON、对象和数据库源规范化简单键。保留字符串前导零和大小写，排除非有限数字、复杂对象或集合。</summary>
    /// <param name="value">一行中的标识列值或父标识列值。</param>
    /// <returns>空值返回空；其他值按固定区域形成稳定文本键。</returns>
    private static string? ReadKey(object? value) => value switch
    {
        null or DBNull => null,
        string text => string.IsNullOrWhiteSpace(text) ? null : text,
        decimal number => number.ToString("G29", CultureInfo.InvariantCulture),
        double number when double.IsFinite(number) => number.ToString("R", CultureInfo.InvariantCulture),
        float number when float.IsFinite(number) => number.ToString("R", CultureInfo.InvariantCulture),
        Guid or byte or sbyte or short or ushort or int or uint or long or ulong => Convert.ToString(value, CultureInfo.InvariantCulture),
        _ => throw new ReportLayoutException("层级标识列和父标识列仅支持字符串、有限数值或 GUID。"),
    };
}
