namespace ArtsReport.Core;

/// <summary>
/// 表示报表中的表格组件，包含行和单元格定义。
/// </summary>
public sealed class TableObject : ReportComponent
{
    /// <summary>获取或设置是否按纸面高度自动纵向分页，对应原生FRX的CanBreak；默认true兼容旧产品模板。关闭后仍执行行PageBreak，整段可能超出纸高，不控制合并格切片。</summary>
    public bool VerticalPagination { get; set; } = true;

    /// <summary>
    /// 获取或设置表格列集合；旧模板为空时按照行内最大单元格数自动均分。
    /// </summary>
    public List<TableColumn> Columns { get; set; } = [];

    /// <summary>
    /// 获取或设置表格行集合。
    /// </summary>
    public List<TableRow> Rows { get; set; } = [];

    /// <summary>
    /// 获取或设置重复标题总开关，同时启用横向固定列和纵向固定行；独立轴开关与其取或。
    /// </summary>
    public bool RepeatHeader { get; set; }

    /// <summary>获取或设置仅在横向续页重复固定列（行标题）；与RepeatHeader总开关取或，不控制纵向固定行。</summary>
    public bool RepeatRowHeaders { get; set; }

    /// <summary>获取或设置仅在纵向续页重复固定行（列标题）；与RepeatHeader总开关取或，不控制横向固定列。</summary>
    public bool RepeatColumnHeaders { get; set; }

    /// <summary>获取或设置超出纸面可用宽度时是否按完整列分页；产品旧模型默认关闭，原生FRX默认启用。</summary>
    public bool HorizontalPagination { get; set; }

    /// <summary>获取或设置横向分页固定重复列数；运行时最多为逻辑列数减一，声明值保持不变。由RepeatHeader或RepeatRowHeaders启用重复。</summary>
    public int HeaderColumnCount { get; set; }

    /// <summary>获取或设置宽表二维页序，默认与原生一致为先右后下。</summary>
    public ReportTablePageOrder PageOrder { get; set; }

    /// <summary>获取或设置动态宽表在同一页内折行排印时相邻面板的纵向间距，单位为毫米，必须为有限非负数。</summary>
    public double WrappedGap { get; set; }

    /// <summary>获取或设置固定表头行数；null兼容历史单行表头，显式0表示无表头。显式正值在运行时最多保留Rows.Count-1行，保证仍有明细；保存不改写声明值。</summary>
    public int? HeaderRowCount { get; set; }

    /// <summary>计算有效固定行数；非法负数明确拒绝，空表返回0，历史null保持原有单行样式语义。</summary>
    /// <returns>当前行集合可使用的表头行数。</returns>
    public int GetEffectiveHeaderRowCount()
    {
        if (HeaderRowCount < 0) throw new ArgumentOutOfRangeException(nameof(HeaderRowCount), "表头行数必须为非负整数，留空兼容旧单行配置。");
        return HeaderRowCount is { } count ? Math.Min(count, Math.Max(0, Rows.Count - 1)) : Math.Min(1, Rows.Count);
    }
}
