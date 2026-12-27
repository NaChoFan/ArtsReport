using ArtsReport.Compatibility.FastReport.Prepared;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Compatibility.FastReport;

/// <summary>把支持的准备页恢复为既有布局；不取数/执行模板。产品模块不重编码，原生Code39只按已支持参数确定编码，其他外观明确拒绝。</summary>
public sealed class FpxPreparedLayoutReader
{
    private static readonly HashSet<string> PageAttributes = new(StringComparer.Ordinal)
    { "Name", "Alias", "PaperWidth", "PaperHeight", "LeftMargin", "TopMargin", "RightMargin", "BottomMargin", "Landscape", "MirrorMargins", "Visible", "ArtsReport.PageNumber", "ArtsReport.LogicalPageNumber" };
    private static readonly HashSet<string> BandAttributes = new(StringComparer.Ordinal)
    { "Name", "Alias", "Left", "Top", "Width", "Height", "Visible" };
    // 这些属性的作用已在准备时体现；恢复阶段不能重新取数、排序、分组或分页。
    private static readonly HashSet<string> FrozenBandFlow = new(StringComparer.Ordinal)
    { "DataSource", "Relation", "Filter", "Condition", "RowCount", "KeepDetail", "KeepTogether", "KeepWithData", "StartNewPage", "FirstRowStartsNewPage",
        "ResetPageNumber", "PrintOn", "PrintOnBottom", "PrintIfDatasourceEmpty", "RepeatOnEveryPage", "CanGrow", "CanShrink", "CanBreak", "Child" };

    /// <summary>读取并恢复已准备页面，不经过ReportDataService、LayoutEngine或C#；保留输入流所有权和结构限额。</summary>
    /// <param name="stream">XML/Gzip原生FPX流，从当前位置读取，保留宿主流所有权。</param>
    /// <param name="options">源结构及展开限额。</param>
    /// <param name="cancellationToken">本次合作取消令牌。</param>
    /// <returns>标题、可渲染布局以及未丢弃的原始资源/目录结构。</returns>
    public async Task<FpxPreparedLayoutDocument> ReadAsync(Stream stream, FpxReadOptions? options = null, CancellationToken cancellationToken = default)
    {
        var source = await new FpxPreparedXmlReader().ReadAsync(stream, options, cancellationToken).ConfigureAwait(false);
        FpxSnapshotMetadata.ValidateVersion(source.SourceXml.Root!);
        ReportLayoutDocument layout = new();
        FpxLayoutReadContext context = new(new FpxPictureResources(source.SourceXml.Root!), cancellationToken);
        foreach (FpxPreparedXmlNode page in source.Pages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            layout.Pages.Add(RestorePage(page, layout.Pages.Count + 1, context));
        }
        FpxOutlineSnapshot.Restore(source.OutlineSnapshot, layout, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return new(source, layout, context.Pictures.FullyMapped);
    }

    private static ReportLayoutPage RestorePage(FpxPreparedXmlNode node, int number, FpxLayoutReadContext context)
    {
        CancellationToken token = context.CancellationToken; FpxPictureResources resources = context.Pictures;
        FpxValues.Attributes(node, PageAttributes);
        if (!FpxValues.Boolean(node, "Visible", true)) throw FpxDiagnostics.At("FPX隐藏准备页尚未恢复", node);
        bool landscape = FpxValues.Boolean(node, "Landscape", false);
        double width = FpxValues.Number(node, "PaperWidth", landscape ? 297 : 210, true);
        double height = FpxValues.Number(node, "PaperHeight", landscape ? 210 : 297, true);
        double left = FpxValues.Number(node, "LeftMargin", 10, true), right = FpxValues.Number(node, "RightMargin", 10, true);
        double top = FpxValues.Number(node, "TopMargin", 10, true), bottom = FpxValues.Number(node, "BottomMargin", 10, true);
        if (width <= 0 || height <= 0 || left + right > width || top + bottom > height) throw FpxDiagnostics.At("FPX纸张或边距无效", node);
        if (FpxValues.Boolean(node, "MirrorMargins", false) && number % 2 == 0) (left, right) = (right, left);
        // 只跳过源模板中未打印的带，不把水印/复杂页面属性误当作不存在。
        if (node.SourcePrototype?.Elements().Any(element => !TryBandKind(element.Name.LocalName, out _)) == true)
            throw FpxDiagnostics.At("FPX源页复杂属性尚未恢复", node);
        ReportLayoutPage page = new() { PageNumber = FpxSnapshotMetadata.PageNumber(node, "ArtsReport.PageNumber", number),
            LogicalPageNumber = FpxSnapshotMetadata.PageNumber(node, "ArtsReport.LogicalPageNumber", number), Width = width, Height = height };
        foreach (FpxPreparedXmlNode band in node.Children)
        {
            token.ThrowIfCancellationRequested();
            if (band.TypeName == FpxWatermarkSnapshot.Element)
            {
                if (page.Watermark is not null) throw FpxDiagnostics.At("FPX产品页面水印重复", band);
                page.Watermark = FpxWatermarkSnapshot.Read(band, resources);
                continue;
            }
            if (!TryBandKind(band.TypeName, out ReportBandKind kind)) throw FpxDiagnostics.At("FPX页面可视对象尚未恢复：" + band.TypeName, band);
            FpxValues.Attributes(band, BandAttributes, FrozenBandFlow);
            // 只接收已映射基础组件；复杂带属性不能被“忽略未打印源孩子”的规则一并吞掉。
            if (band.SourcePrototype?.Elements().Any(element => !FrxReportTemplateSerializer.IsPreparedVisualType(element.Name.LocalName)) == true)
                throw FpxDiagnostics.At("FPX源带含尚未恢复的复杂属性或对象", band);
            double bandLeft = left + Units(FpxValues.Number(band, "Left", 0));
            double bandTop = top + Units(FpxValues.Number(band, "Top", 0));
            LayoutBand target = new() { SourceName = FpxValues.Text(band, "Name") ?? band.TypeName, Kind = kind,
                Bounds = new(bandLeft, bandTop, Units(FpxValues.Number(band, "Width", (width - left - right) * 3.78, true)), Units(FpxValues.Number(band, "Height", 0, true))) };
            bool visible = FpxValues.Boolean(band, "Visible", true);
            foreach (FpxPreparedXmlNode component in band.Children)
            {
                token.ThrowIfCancellationRequested();
                LayoutComponent restored = RestoreComponent(component, bandLeft, bandTop, context);
                restored.IsVisible &= visible; target.Components.Add(restored);
            }
            page.Bands.Add(target);
        }
        return page;
    }

    /// <summary>递归恢复有界的显式准备节点，容器子对象相对父级原点，所有层复用同一资源与取消上下文。</summary>
    private static LayoutComponent RestoreComponent(FpxPreparedXmlNode node, double left, double top, FpxLayoutReadContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        var result = node.TypeName switch
        {
            nameof(PictureObject) => FrxReportTemplateSerializer.RestorePreparedPicture(node, left, top, context.Pictures),
            nameof(BarcodeObject) => FrxReportTemplateSerializer.RestorePreparedBarcode(node, left, top, context),
            nameof(TableObject) or "TableResult" => FrxReportTemplateSerializer.RestorePreparedTable(node, left, top, context.CancellationToken),
            _ => FrxReportTemplateSerializer.RestorePreparedVisual(node, left, top),
        };
        if (result.Content is ContainerLayoutContent box)
            foreach (var item in node.Children) box.Components.Add(RestoreComponent(item, 0, 0, context));
        return result;
    }

    private static double Units(double value) => FrxReportTemplateSerializer.PreparedMillimeters(value);

    private static bool TryBandKind(string name, out ReportBandKind kind)
    {
        string value = name.EndsWith("Band", StringComparison.Ordinal) ? name[..^4] : "";
        return Enum.TryParse(value, false, out kind) && Enum.IsDefined(kind);
    }
}
