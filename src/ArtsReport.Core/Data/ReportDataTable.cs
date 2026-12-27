namespace ArtsReport.Core;

/// <summary>
/// 表示运行时报表数据表。
/// </summary>
public sealed class ReportDataTable
{
    /// <summary>
    /// 初始化 <see cref="ReportDataTable"/> 类的新实例。
    /// </summary>
    public ReportDataTable()
    {
    }

    /// <summary>
    /// 初始化 <see cref="ReportDataTable"/> 类的新实例。
    /// </summary>
    /// <param name="name">数据表名称。</param>
    /// <param name="rows">数据行集合。</param>
    public ReportDataTable(string name, IEnumerable<ReportDataRow> rows)
    {
        Name = name;
        Rows = rows.ToList();
    }

    /// <summary>
    /// 获取或设置数据表名称。
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 获取或设置数据行集合。
    /// </summary>
    public List<ReportDataRow> Rows { get; set; } = [];

    /// <summary>获取命令完成且读取器关闭后的输出参数值，按参数名索引；DBNull 规范为空，不写回模板。</summary>
    public Dictionary<string, object?> OutputParameters { get; } = new(StringComparer.OrdinalIgnoreCase);
}
