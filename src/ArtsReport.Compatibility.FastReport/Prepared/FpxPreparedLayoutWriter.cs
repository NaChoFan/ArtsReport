using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport.Prepared;
using ArtsReport.Layout;

namespace ArtsReport.Compatibility.FastReport;

/// <summary>将已支持的文字/图形/图片/表格和最终条码模块准备布局写成XML或Gzip FPX；不取数或重编码，先完整验证再触及输出流。</summary>
public sealed class FpxPreparedLayoutWriter
{
    /// <summary>写原生preparedreport/pages结构及本产品快照元数据，不保存模板/脚本/数据连接，不重新Prepare。</summary>
    /// <param name="stream">宿主拥有的可写流，从当前位置写，不关闭、不清空；实际写入失败可能留下部分字节。</param>
    /// <param name="layout">已准备的布局，调用期间不得并发修改。</param>
    /// <param name="title">准备结果标题。</param>
    /// <param name="cancellationToken">合作取消令牌。</param>
    /// <returns>验证并写入完成的任务；不打开窗口或打印。</returns>
    public Task WriteAsync(Stream stream, ReportLayoutDocument layout, string title, CancellationToken cancellationToken = default) =>
        WriteAsync(stream, layout, title, null, cancellationToken);

    /// <summary>按本次压缩策略写准备文件；先验证XML和完整压缩载荷，再写调用方流，选项在开始时复制。</summary>
    /// <param name="stream">调用方拥有的可写流，不定位、不清空、不关闭。</param>
    /// <param name="layout">当前最终布局，调用期间不得并发修改。</param>
    /// <param name="title">准备结果标题。</param>
    /// <param name="options">单次输出选项，null为未压缩；不修改全局配置。</param>
    /// <param name="cancellationToken">合作取消令牌，实际写流失败或取消可能留下部分字节。</param>
    /// <returns>完整验证及写入任务，不重新Prepare。</returns>
    public Task WriteAsync(Stream stream, ReportLayoutDocument layout, string title, FpxWriteOptions? options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(title);
        return WriteWithInfoAsync(stream, layout, new FpxReportInfo { Name = title }, options, cancellationToken);
    }

    /// <summary>按不可变信息快照保存已准备布局；旧标题重载委托本入口，避免平行序列化器或null重载歧义。</summary>
    /// <param name="stream">调用方拥有的输出流，不关闭/定位/清空。</param>
    /// <param name="layout">最终布局，调用期间不得并发修改。</param>
    /// <param name="reportInfo">同批信息快照，不自动生成日期或解释版本。</param>
    /// <param name="options">单次压缩策略，null沿用未压缩默认。</param>
    /// <param name="cancellationToken">合作取消令牌。</param>
    /// <returns>完整校验和写入任务，写流中断可能留下部分字节。</returns>
    public async Task WriteWithInfoAsync(Stream stream, ReportLayoutDocument layout, FpxReportInfo reportInfo, FpxWriteOptions? options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream); ArgumentNullException.ThrowIfNull(layout); ArgumentNullException.ThrowIfNull(reportInfo);
        ArgumentNullException.ThrowIfNull(reportInfo.Name);
        if (!stream.CanWrite) throw new ArgumentException("FPX输出流不可写。", nameof(stream));
        cancellationToken.ThrowIfCancellationRequested();
        bool compress = options?.Compress ?? false;
        FpxReadBudget budget = new(new FpxReadOptions(), cancellationToken);
        budget.Characters(reportInfo.Name.Length);
        for (int index = 0; index < 8; index++) budget.InputNode(1);
        XElement pages = new("pages");
        FpxPictureWriteResources resources = new(budget);
        int pageIndex = 0;
        foreach (ReportLayoutPage page in layout.Pages)
        {
            pageIndex++;
            cancellationToken.ThrowIfCancellationRequested();
            XElement target = new("ReportPage", A("PaperWidth", page.Width), A("PaperHeight", page.Height),
                A("LeftMargin", 0), A("RightMargin", 0), A("TopMargin", 0), A("BottomMargin", 0),
                A("ArtsReport.PageNumber", page.PageNumber == 0 ? pageIndex : page.PageNumber),
                A("ArtsReport.LogicalPageNumber", page.LogicalPageNumber == 0 ? pageIndex : page.LogicalPageNumber));
            Count(target, 3, budget);
            if (page.Watermark is { } watermark) target.Add(FpxWatermarkSnapshot.Write(watermark, resources, budget));
            foreach (LayoutBand band in page.Bands)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!Enum.IsDefined(band.Kind)) throw new InvalidDataException("FPX带类型无效。");
                XElement child = new(band.Kind + "Band", new XAttribute("Name", band.SourceName),
                    A("Left", band.Bounds.Left * 3.78), A("Top", band.Bounds.Top * 3.78),
                    A("Width", band.Bounds.Width * 3.78), A("Height", band.Bounds.Height * 3.78));
                Count(child, 4, budget);
                foreach (LayoutComponent component in band.Components)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    XElement text = FrxReportTemplateSerializer.CreatePreparedVisualElement(component, band.Bounds, resources, budget);
                    Count(text, 5, budget); child.Add(text);
                }
                target.Add(child);
            }
            pages.Add(target);
        }
        XElement? outlines = FpxOutlineSnapshot.Write(layout.Outlines, budget);
        string version = FpxSnapshotMetadata.SnapshotVersion(pages);
        if (outlines is not null && version is not (FpxInteractionMetadata.DetailVersion or FpxSnapshotMetadata.ContainerVersion or FpxInteractionMetadata.TableCellVersion))
            version = FpxInteractionMetadata.Version;
        XDocument document = new(new XElement("preparedreport", new XAttribute("ReportInfo.Name", reportInfo.Name),
            new XAttribute("ArtsReport.SnapshotVersion", version), pages, new XElement("sourcepages"), new XElement("dictionary"),
            new XElement("bookmarks"), new XElement("outline"), resources.Section, outlines));
        reportInfo.WriteAttributes(document.Root!, budget);
        using FpxOutputBuffer buffer = new(budget.MaximumBytes);
        await document.SaveAsync(buffer, SaveOptions.None, cancellationToken).ConfigureAwait(false);
        // 输出也遵守默认64MiB/结构/展开预算及正式解码规则；不复制颜色/字体/可恢复属性的另一套验证器。
        buffer.Position = 0;
        _ = await new FpxPreparedLayoutReader().ReadAsync(buffer, cancellationToken: cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested(); buffer.Position = 0;
        if (!compress)
        {
            await buffer.CopyToAsync(stream, cancellationToken).ConfigureAwait(false);
            return;
        }
        // 压缩结束时才写CRC/ISIZE尾部；先完整关闭内部Gzip，再读回校验，不能提前触及宿主输出。
        using FpxOutputBuffer packed = new(budget.MaximumBytes);
        await using (GZipStream gzip = new(packed, CompressionLevel.Optimal, leaveOpen: true))
            await buffer.CopyToAsync(gzip, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested(); packed.Position = 0;
        _ = await new FpxPreparedLayoutReader().ReadAsync(packed, cancellationToken: cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested(); packed.Position = 0;
        await packed.CopyToAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    internal static void Count(XElement element, int depth, FpxReadBudget budget)
    {
        budget.InputNode(depth); budget.Characters(element.Name.LocalName.Length);
        foreach (XAttribute attribute in element.Attributes())
        { budget.InputNode(depth); budget.Characters((long)attribute.Name.LocalName.Length + attribute.Value.Length); }
    }

    internal static XAttribute A(string name, double value)
    {
        if (!double.IsFinite(value)) throw new InvalidDataException("FPX写出数值必须有限：" + name);
        return new(name, value.ToString("R", CultureInfo.InvariantCulture));
    }
}
