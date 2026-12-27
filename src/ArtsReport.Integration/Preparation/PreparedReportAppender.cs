using System.Globalization;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Integration.Preparation;

/// <summary>合并按批次准备的报表，保留已求值结果，仅重定位新批次的物理页引用。</summary>
internal static class PreparedReportAppender
{
    /// <summary>读取原快照并接管尚未发布的新布局，不对旧批次重做分页、表达式求值或链接重定位。</summary>
    /// <param name="previous">调用方可能仍持有的历史快照，其页面、链接和目录均不得就地修改。</param>
    /// <param name="next">本次由布局引擎独立生成的布局，交接后允许就地调整新批次的物理页码。</param>
    /// <param name="token">准备事务的取消令牌。</param>
    /// <returns>物理页序连续、目录按批次排列的合并结果。</returns>
    /// <exception cref="OperationCanceledException">追加期间被取消，未完成的结果不会发布。</exception>
    internal static ReportLayoutDocument Append(ReportLayoutDocument previous, ReportLayoutDocument next, CancellationToken token)
    {
        int offset = previous.Pages.Count;
        var result = new ReportLayoutDocument();
        foreach (ReportLayoutPage page in previous.Pages)
        {
            token.ThrowIfCancellationRequested();
            // 已加载的准备文件可能有独立页号。重新创建页面外壳，保持旧实例及其带内容不变。
            result.Pages.Add(new()
            {
                PageNumber = result.Pages.Count + 1,
                LogicalPageNumber = page.LogicalPageNumber,
                Width = page.Width,
                Height = page.Height,
                Bands = page.Bands,
                Watermark = page.Watermark,
            });
        }

        var shifted = new HashSet<LayoutComponent>(ReferenceEqualityComparer.Instance);
        foreach (ReportLayoutPage page in next.Pages)
        {
            token.ThrowIfCancellationRequested();
            page.PageNumber = result.Pages.Count + 1;
            if (offset > 0)
            {
                foreach (LayoutBand band in page.Bands)
                    ShiftLinks(band.Components, offset, shifted, token);
            }
            result.Pages.Add(page);
        }

        ShiftOutlines(next.Outlines, offset, token);
        result.Outlines.AddRange(previous.Outlines);
        result.Outlines.AddRange(next.Outlines);
        return result;
    }

    /// <summary>正整数页码相对新批次第一页，连同越界值一起平移，避免无效引用意外命中旧页。书签、网址和明细参数保持原文。</summary>
    /// <param name="components">单个带或嵌套层的已准备组件。</param>
    /// <param name="offset">先前已准备的物理页数。</param>
    /// <param name="shifted">按引用记录已经平移的页码链接，分页片段可能共享同一子项。</param>
    /// <param name="token">每处理一个组件检查取消。</param>
    /// <exception cref="OperationCanceledException">宿主取消正在进行的准备。</exception>
    private static void ShiftLinks(List<LayoutComponent> components, int offset, HashSet<LayoutComponent> shifted, CancellationToken token)
    {
        foreach (LayoutComponent component in components)
        {
            token.ThrowIfCancellationRequested();
            if (component.HyperlinkKind == ReportHyperlinkKind.PageNumber &&
                int.TryParse(component.HyperlinkValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out int page) &&
                page > 0 && shifted.Add(component))
            {
                // 使用更宽的中间类型，极大的无效目标不能溢出成另一个有效页码。
                component.HyperlinkValue = ((long)page + offset).ToString(CultureInfo.InvariantCulture);
            }

            if (component.Content is ContainerLayoutContent container)
                ShiftLinks(container.Components, offset, shifted, token);
            else if (component.Content is SubreportLayoutContent subreport)
                ShiftLinks(subreport.ExpandedComponents, offset, shifted, token);
        }
    }

    /// <summary>目录中的页码指向实际页面，仅移动新批次的页号，保持各项的页内坐标及输出资格。</summary>
    /// <param name="nodes">新布局当前层的完整目录项。</param>
    /// <param name="offset">先前已准备的物理页数。</param>
    /// <param name="token">逐项检查的取消令牌。</param>
    /// <exception cref="OperationCanceledException">宿主取消正在进行的准备。</exception>
    private static void ShiftOutlines(List<LayoutOutlineNode> nodes, int offset, CancellationToken token)
    {
        foreach (LayoutOutlineNode node in nodes)
        {
            token.ThrowIfCancellationRequested();
            node.PageNumber = checked(node.PageNumber + offset);
            ShiftOutlines(node.Children, offset, token);
        }
    }
}
