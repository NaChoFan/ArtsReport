using System.IO;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace Demo.Examples.Export;

/// <summary>
/// 用同一张销售单生成 PDF、Excel 或 HTML，只需替换输出格式。
/// </summary>
public static class SalesExport
{
    /// <summary>
    /// 把两行商品和标题填入模板，返回可写入文件或直接下载的内容。
    /// </summary>
    /// <param name="format">默认生成 PDF，传入 <c>RenderFormat.Xlsx</c> 可生成 Excel。</param>
    /// <param name="caption">覆盖模板的 Caption 标题参数。</param>
    /// <param name="cancellationToken">可取消模板读取和渲染。</param>
    /// <returns>目标文件的完整字节。此方法不写入磁盘。</returns>
    public static async Task<byte[]> ExportSalesAsync(
        RenderFormat format = RenderFormat.Pdf,
        string caption = "销售发货单 · 上海门店",
        CancellationToken cancellationToken = default)
    {
        // 1. 模板随项目复制到输出目录，运行时从程序所在目录读取。
        string templatePath = Path.Combine(AppContext.BaseDirectory, "templates", "sales.artsreport.json");
        using var report = await Report.FromFileAsync(templatePath, cancellationToken);

        // 2. Items 对应模板中的明细表，JSON 的每个对象生成一行。
        report.RegisterJsonData("Items", """
            [
              { "Name": "笔记本", "Quantity": 2, "Price": 15, "Amount": 30 },
              { "Name": "签字笔", "Quantity": 3, "Price": 4,  "Amount": 12 }
            ]
            """);

        // 3. Caption 是单个标题，和上面的多行数据分开设置。
        report.SetParameter("Caption", caption);

        // 4. RenderAsync 自动完成排版并生成目标格式。
        RenderResult result = await report.RenderAsync(format, cancellationToken);
        return result.Content;
    }
}
