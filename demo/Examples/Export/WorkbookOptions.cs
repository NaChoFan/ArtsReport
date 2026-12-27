using System.IO;
using ArtsReport.Export.Excel;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace Demo.Examples.Export;

/// <summary>
/// 示例：使用 <see cref="XlsxExportOptions"/> 配置 Excel 冻结窗格、工作表页签颜色与按页打印缩放。
/// 适用场景：财务报表或月末盘点表导出 Excel 后直接供业务人员筛选、滚动核对与纸面打印。
/// </summary>
public static class WorkbookOptions
{
    /// <summary>
    /// 生成 15 行盘点明细并导出为带冻结行列、自定义页签色及打印缩放的 <c>.xlsx</c> 工作簿。
    /// </summary>
    /// <param name="frozenRowCount">顶部冻结的行数（按导出后 Excel 网格计，含模板留白行，默认 3 行）。</param>
    /// <param name="frozenColumnCount">左侧冻结的列数（默认 2 列）。</param>
    /// <param name="tabColorHex">Excel 底部工作表页签的十六进制颜色（例如 <c>#14758A</c>）。</param>
    /// <param name="fitToPage">是否启用“调整为一页宽”的 Excel 打印缩放设置。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>生成的 Excel（<c>.xlsx</c>）文件字节数组。</returns>
    public static async Task<byte[]> FreezeWorksheetHeadersAsync(
        int frozenRowCount = 3,
        int frozenColumnCount = 2,
        string tabColorHex = "#14758A",
        bool fitToPage = true,
        CancellationToken cancellationToken = default)
    {
        // 第 1 步：加载模板并绑定 15 行盘点明细数据。
        using Report report = new();
        string templatePath = Path.Combine(AppContext.BaseDirectory, "templates", "sales.artsreport.json");
        await report.LoadAsync(templatePath, cancellationToken).ConfigureAwait(false);

        report.SetParameter("Caption", "月末库存盘点表");

        var rows = Enumerable.Range(1, 15).Select(index => new
        {
            Name = $"盘点商品 {index:D2}",
            Quantity = index,
            Price = 10m,
            Amount = index * 10m
        });
        report.RegisterData(rows, "Items");

        // 第 2 步：先执行排版准备。
        await report.PrepareAsync(cancellationToken).ConfigureAwait(false);

        // 第 3 步：构造 XlsxExportOptions 并传递给 RenderPreparedAsync 导出 Excel。
        var options = new XlsxExportOptions
        {
            FrozenRowCount = frozenRowCount,
            FrozenColumnCount = frozenColumnCount,
            TabColor = tabColorHex,
            FitToPage = fitToPage
        };

        RenderResult result = await report
            .RenderPreparedAsync(RenderFormat.Xlsx, options, cancellationToken)
            .ConfigureAwait(false);

        return result.Content;
    }
}
