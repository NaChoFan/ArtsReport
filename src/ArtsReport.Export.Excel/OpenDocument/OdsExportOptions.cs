namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>单次ODS导出视图选项；未指定时保持原生单元格导出且不冻结，不保存在报表实例中。</summary>
public sealed class OdsExportOptions
{
    /// <summary>顶部冻结行数，默认0不冻结；允许0至1048575，保留至少一行可滚动区域。</summary>
    public int FrozenRowCount { get; init; }

    /// <summary>左侧冻结列数，默认0不冻结；允许0至16383，保留至少一列可滚动区域。</summary>
    public int FrozenColumnCount { get; init; }

    /// <summary>按一基实际输出表序号覆盖两轴；未命中沿用统一计数，命中空选项取消该表冻结，空值条目无效。</summary>
    public IReadOnlyDictionary<int, OdsFreezePaneOptions>? WorksheetFreezePanes { get; init; }

    /// <summary>
    /// 获取或设置是否允许将与绘图或单元格重叠的普通文本自动转换为 ODF 原生文本框（draw:text-box）；
    /// 默认 false，严格保持重叠检测报错契约。
    /// </summary>
    public bool AllowOverlappingTextBoxes { get; init; }
}
