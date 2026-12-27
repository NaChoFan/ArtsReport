using System.IO;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace Demo.Examples.Export;

/// <summary>
/// 示例：一套代码导出 ArtsReport 支持的全部 31 种文件格式（PDF、HTML、XLSX、DOCX、PNG、SVG、ODS、PPTX、ZPL 等）。
/// 适用场景：业务系统按用户选择的导出类型，复用同一次排版结果导出不同目标文件。
/// </summary>
public static class SalesExport
{
    /// <summary>
    /// 加载销售发货单模板并绑定示例商品，先排版一次再按指定的 <see cref="RenderFormat"/> 导出字节数组。
    /// </summary>
    /// <param name="format">目标输出格式枚举（支持全部 31 种 <see cref="RenderFormat"/>，例如 <c>Pdf</c>、<c>Xlsx</c>、<c>Html</c>）。</param>
    /// <param name="caption">报表标题参数，覆盖模板默认标题。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>目标格式文件的完整字节数组。</returns>
    public static async Task<byte[]> ExportSalesAsync(
        RenderFormat format = RenderFormat.Pdf,
        string caption = "销售发货单 · 上海门店",
        CancellationToken cancellationToken = default)
    {
        // 第 1 步：加载销售发货单模板。
        using Report report = new();
        string templatePath = Path.Combine(AppContext.BaseDirectory, "templates", "sales.artsreport.json");
        await report.LoadAsync(templatePath, cancellationToken).ConfigureAwait(false);

        // 第 2 步：设置参数并绑定 JSON 明细数据（数据源名 Items 与字段名需与模板一致）。
        report.SetParameter("Caption", caption);
        report.RegisterJsonData("Items", """
            [
              { "Name": "笔记本", "Quantity": 2, "Price": 15, "Amount": 30 },
              { "Name": "签字笔", "Quantity": 3, "Price": 4,  "Amount": 12 }
            ]
            """);

        // 第 3 步：调用 PrepareAsync 固定排版结果；如需同时导出 PDF 与 XLSX，可多次复用 ExportAsync 而无需重复查数。
        await report.PrepareAsync(cancellationToken).ConfigureAwait(false);

        // 第 4 步：将排版结果按指定 format 写入内存流并返回字节数组。
        using var outputStream = new MemoryStream();
        await report.ExportAsync(format, outputStream, cancellationToken).ConfigureAwait(false);
        return outputStream.ToArray();
    }
}
