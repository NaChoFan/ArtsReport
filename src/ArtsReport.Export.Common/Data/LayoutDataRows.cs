using ArtsReport.Layout;

namespace ArtsReport.Export.Common.Data;

/// <summary>为按行写出的 CSV 与 SpreadsheetML 提供一致的嵌套正文顺序。</summary>
internal static class LayoutDataRows
{
    /// <summary>每层按纵、横坐标稳定排序，遇到容器和内联子报表时在原位置展开子项。</summary>
    /// <param name="components">已按输出用途筛选的带内容或子内容，坐标在同一层内比较。</param>
    /// <returns>保留完整表格的叶组件序列，不在格式层重新执行数据绑定。</returns>
    internal static IEnumerable<LayoutComponent> Enumerate(IEnumerable<LayoutComponent> components)
    {
        foreach (var item in components.OrderBy(c => c.Bounds.Top).ThenBy(c => c.Bounds.Left))
        {
            if (item.Content is ContainerLayoutContent or SubreportLayoutContent)
            {
                foreach (var child in Enumerate(item.GetChildren())) yield return child;
            }
            else yield return item;
        }
    }
}
