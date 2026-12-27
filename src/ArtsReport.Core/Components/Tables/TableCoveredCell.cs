namespace ArtsReport.Core;

/// <summary>保存合并区域中暂不显示的物理单元格；拆分或模板回写时可恢复正文和格式，不参与表达式求值。</summary>
public sealed class TableCoveredCell
{
    /// <summary>获取或设置所属行中的零基物理列号。</summary>
    public int Column { get; set; }

    /// <summary>获取或设置被覆盖位置的原始单元格数据。</summary>
    public TableCell Cell { get; set; } = new();
}
