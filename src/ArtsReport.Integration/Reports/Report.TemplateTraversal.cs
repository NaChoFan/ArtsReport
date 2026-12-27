using ArtsReport.Core;

namespace ArtsReport.Integration;

public partial class Report
{
    /// <summary>组件查找和失败定位共用页面先序元数据遍历；引用去重防循环，不跨独立子报表命名域或加载外部模板。</summary>
    private static IEnumerable<(object Node, string Path)> EnumerateTemplateNodes(ReportDocument owner, bool includePaths)
    {
        Stack<(object Node, string Path)> pending = new();
        for (int index = owner.Pages.Count - 1; index >= 0; index--) pending.Push((owner.Pages[index], includePaths ? $"/Pages/{index}" : string.Empty));
        HashSet<object> visited = new(ReferenceEqualityComparer.Instance);
        while (pending.TryPop(out var current))
        {
            if (!visited.Add(current.Node)) continue;
            yield return current;
            switch (current.Node)
            {
                case ReportPage page:
                    for (int index = page.Bands.Count - 1; index >= 0; index--) pending.Push((page.Bands[index], includePaths ? $"{current.Path}/Bands/{index}" : string.Empty));
                    break;
                case ReportBand band:
                    for (int index = band.Components.Count - 1; index >= 0; index--) pending.Push((band.Components[index], includePaths ? $"{current.Path}/Components/{index}" : string.Empty));
                    break;
                case ContainerObject container:
                    for (int index = container.Components.Count - 1; index >= 0; index--) pending.Push((container.Components[index], includePaths ? $"{current.Path}/Components/{index}" : string.Empty));
                    break;
            }
        }
    }
}
