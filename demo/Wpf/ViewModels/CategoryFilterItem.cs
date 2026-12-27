using Demo.Examples.Catalog;

namespace Demo.Wpf.ViewModels;

/// <summary>
/// 表示导航栏顶部的分类筛选项（“全部分类”或单个业务分类）。
/// </summary>
public sealed class CategoryFilterItem
{
    /// <summary>
    /// 获取对应分类枚举；为 <see langword="null"/> 表示显示全部分类。
    /// </summary>
    public ExampleCategory? Category { get; init; }

    /// <summary>
    /// 获取显示在筛选下拉框中的中文标签（含示例数量）。
    /// </summary>
    public required string DisplayText { get; init; }

    /// <inheritdoc />
    public override string ToString()
    {
        return DisplayText;
    }
}
