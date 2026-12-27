using Demo.Examples.Catalog;

namespace Demo.WinForms.Models;

/// <summary>
/// 表示 WinForms 左侧导航栏分类筛选下拉框的单个业务分类项。
/// </summary>
public sealed class CategoryFilterItem
{
    /// <summary>
    /// 获取对应分类枚举；为 <see langword="null"/> 表示全部分类。
    /// </summary>
    public ExampleCategory? Category { get; init; }

    /// <summary>
    /// 获取带数量统计的中文标签文本。
    /// </summary>
    public required string DisplayText { get; init; }

    /// <inheritdoc />
    public override string ToString() => DisplayText;
}
