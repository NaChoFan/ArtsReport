using System.IO;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace Demo.Examples.Layout;

/// <summary>
/// 示例：将已排版完成的页面保存为 FPX 准备快照（<c>SavePreparedAsync</c>），并交由另一个报表实例离线重开导出 PDF。
/// 适用场景：电子单据归档、审批留痕或跨服务传递“已定版页面”，接收方无需原模板和数据库连接。
/// </summary>
public static class PreparedSnapshot
{
    /// <summary>
    /// 准备销售发货单并写入内存 FPX 快照流，再用全新 <see cref="Report"/> 实例加载快照并导出为 PDF。
    /// </summary>
    /// <param name="caption">归档单据的标题文本。</param>
    /// <param name="compress">是否对 FPX 快照启用 Gzip 压缩（开启后显著减小归档体积）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>从重开的 FPX 快照导出的 PDF 字节数组。</returns>
    public static async Task<byte[]> ReopenCompressedPagesAsync(
        string caption = "已归档发货单",
        bool compress = true,
        CancellationToken cancellationToken = default)
    {
        // 第 1 步：加载模板、绑定数据并调用 PrepareAsync 生成最终排版页面。
        using Report producer = new();
        string templatePath = Path.Combine(AppContext.BaseDirectory, "templates", "sales.artsreport.json");
        await producer.LoadAsync(templatePath, cancellationToken).ConfigureAwait(false);

        producer.SetParameter("Caption", caption);
        producer.RegisterJsonData("Items", """[{"Name":"文件夹","Quantity":2,"Price":10,"Amount":20}]""");
        await producer.PrepareAsync(cancellationToken).ConfigureAwait(false);

        // 第 2 步：将准备快照保存到内存流（可落盘或存入对象存储），不再依赖模板和原始数据源。
        using var snapshotStream = new MemoryStream();
        await producer.SavePreparedAsync(
            snapshotStream,
            new FpxWriteOptions { Compress = compress },
            cancellationToken).ConfigureAwait(false);

        // 第 3 步：使用全新的独立 Report 实例重开快照并导出 PDF，验证彻底脱离原模板。
        snapshotStream.Position = 0;
        using Report archiveReader = new();
        await archiveReader.LoadPreparedAsync(snapshotStream, cancellationToken).ConfigureAwait(false);

        RenderResult pdfResult = await archiveReader
            .RenderPreparedAsync(RenderFormat.Pdf, cancellationToken)
            .ConfigureAwait(false);

        return pdfResult.Content;
    }
}
