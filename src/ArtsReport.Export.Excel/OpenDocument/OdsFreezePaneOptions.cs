namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>一张实际输出ODS工作表的完整冻结策略；两轴独立，0表示该轴不冻结。</summary>
public sealed class OdsFreezePaneOptions
{
    /// <summary>顶部冻结行数，允许0至1048575，不按当前使用区域裁剪。</summary>
    public int FrozenRowCount { get; init; }

    /// <summary>左侧冻结列数，允许0至16383，不按当前使用区域裁剪。</summary>
    public int FrozenColumnCount { get; init; }
}
