namespace ArtsReport.Core;

/// <summary>Matrix表头、明细、小计和总计角色的外观模板，复用通用TableCell样式模型。</summary>
public sealed class MatrixAppearanceTemplate
{
    /// <summary>获取或设置静态标题行的外观。左侧使用行标题区样式，数值区使用明细格样式，实际跨度由布局计算。</summary>
    public MatrixRowAppearance? Title { get; set; }

    /// <summary>获取或设置按列维度层号排列的表头行外观。</summary>
    public List<MatrixRowAppearance> Headers { get; set; } = [];
    /// <summary>获取或设置每个动态明细行的外观。</summary>
    public MatrixRowAppearance Detail { get; set; } = new();
    /// <summary>获取或设置各父级行小计外观，索引为父级行维度层号。</summary>
    public List<MatrixRowAppearance> Subtotals { get; set; } = [];
    /// <summary>获取或设置底部总计行外观。</summary>
    public MatrixRowAppearance? Total { get; set; }
}
