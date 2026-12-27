using Demo.Examples.Catalog;

namespace Demo.Avalonia.ViewModels;

/// <summary>
/// 表示分类筛选下拉框中的单个业务分类项。
/// </summary>
public sealed class CategoryFilterItem
{
    /// <summary>
    /// 获取对应分类枚举；为 <see langword="null"/> 表示全部分类。
    /// </summary>
    public ExampleCategory? Category { get; init; }

    /// <summary>
    /// 获取带数量统计的中文分类标题。
    /// </summary>
    public required string DisplayText { get; init; }

    /// <inheritdoc />
    public override string ToString() => DisplayText;
}
