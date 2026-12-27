using System.IO;
using ArtsReport.Integration;

namespace Demo.Examples.Layout;

/// <summary>
/// 示例：使用 <c>PrepareAsync(pagesLimit)</c> 限制准备页数，并将首页渲染为 PNG 缩略图。
/// 适用场景：大数据集报表快速生成首屏预览图，避免完整排版上百页带来的耗时。
/// </summary>
public static class PagePreview
{
    /// <summary>
    /// 绑定指定条数的商品明细，仅排版前 <paramref name="pageLimit"/> 页，并将第 1 页导出为 PNG 图像。
    /// </summary>
    /// <param name="totalRows">模拟传入的商品总行数（范围 1～500，默认 100 行）。</param>
    /// <param name="pageLimit">本次排版允许生成的最大物理页数（必须为正整数，默认 1 页）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>第 1 页的 PNG 图像字节数组。</returns>
    public static async Task<byte[]> RenderFirstPageAsync(
        int totalRows = 100,
        int pageLimit = 1,
        CancellationToken cancellationToken = default)
    {
        // 第 1 步：加载销售单模板，构造大批量明细行并绑定到 Items 数据源。
        using Report report = new();
        string templatePath = Path.Combine(AppContext.BaseDirectory, "templates", "sales.artsreport.json");
        await report.LoadAsync(templatePath, cancellationToken).ConfigureAwait(false);

        var rows = Enumerable.Range(1, totalRows).Select(index => new
        {
            Name = $"库存商品 {index:D3}",
            Quantity = index,
            Price = 5m,
            Amount = index * 5m
        });

        report.RegisterData(rows, "Items");
        report.SetParameter("Caption", $"库存清单（共 {totalRows} 条 · 仅准备前 {pageLimit} 页）");

        // 第 2 步：传入 pagesLimit 限制分页数量，提前停止排版。
        var layout = await report.PrepareAsync(pagesLimit: pageLimit, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        // 第 3 步：RenderPageAsync 使用从 0 开始的页码索引，导出第 1 页 PNG 缩略图。
        return await report.RenderPageAsync(layout, pageIndex: 0, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }
}
