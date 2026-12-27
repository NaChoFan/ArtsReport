namespace ArtsReport.Export.Excel;

/// <summary>表示一个输出工作表完整的冻结策略；作为单次导出选项中的逐表覆盖，不修改报表布局或模板。</summary>
public sealed class XlsxFreezePaneOptions
{
    /// <summary>获取顶部原生冻结行数；null 自动识别该表的顶部逻辑表头，0关闭；有效范围0至1048575。</summary>
    public int? FrozenRowCount { get; init; }

    /// <summary>获取左侧原生冻结列数；null或0不冻结；有效范围0至16383，与行冻结独立。</summary>
    public int? FrozenColumnCount { get; init; }
}
