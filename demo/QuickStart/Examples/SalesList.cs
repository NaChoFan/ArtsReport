using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace Demo.QuickStart.Examples;

/// <summary>
/// 第一张报表入门示例：完整演示“加载模板 → 绑定数据 → 设置标题参数 → 导出 PDF”四个核心步骤。
/// 适用场景：.NET 控制台、后台任务或 Web API 最小化接入 ArtsReport。
/// </summary>
public static class SalesList
{
    /// <summary>
    /// 使用随程序部署的示例模板与 JSON 商品数据生成一张销售清单 PDF 并写入指定路径。
    /// </summary>
    /// <param name="outputPath">目标 PDF 文件路径；所在目录需已存在，已存在同名文件时会被覆盖。</param>
    /// <param name="caption">本次输出的报表标题（覆盖模板 <c>Parameters.Caption</c> 的默认值）。</param>
    /// <param name="cancellationToken">取消令牌；取消时中止加载、排版或写入。</param>
    /// <returns>生成的 PDF 文件字节长度。</returns>
    public static async Task<int> ExportSalesListToPdfAsync(
        string outputPath,
        string caption = "销售清单 · 快速入门",
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        // 第 1 步：创建独立 Report 实例并加载本地 JSON 模板（using 块结束后自动释放临时资源）。
        using var report = new Report();
        string templatePath = Path.Combine(AppContext.BaseDirectory, "hello.artsreport.json");
        await report.LoadAsync(templatePath, cancellationToken).ConfigureAwait(false);

        // 第 2 步：按模板声明的数据源名 Items 绑定 JSON 数组，每个对象生成一行商品明细。
        const string itemsJson = """
            [
              { "Name": "精装笔记本", "Quantity": 2, "Amount": 30.00 },
              { "Name": "中性签字笔", "Quantity": 3, "Amount": 12.00 }
            ]
            """;
        report.RegisterJsonData("Items", itemsJson);

        // 第 3 步：设置运行时标题参数（只影响本次渲染，不会修改磁盘上的模板文件）。
        report.SetParameter("Caption", caption);

        // 第 4 步：调用 RenderAsync 生成 PDF 字节并落盘（Web 项目可直接将 pdf.Content 作为文件响应返回）。
        RenderResult pdf = await report.RenderAsync(RenderFormat.Pdf, cancellationToken).ConfigureAwait(false);
        await File.WriteAllBytesAsync(outputPath, pdf.Content, cancellationToken).ConfigureAwait(false);

        return pdf.Content.Length;
    }
}
