using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace Demo.Examples.Components;

/// <summary>
/// 示例：一次性生成并对比 ArtsReport 支持的全部 26 种一维码、二维码与 GS1 条码。
/// 适用场景：商品条码、物流单码、医疗 GS1 DataBar、PDF417 及二维码选型参考。
/// </summary>
public static class ProductBarcodes
{
    /// <summary>
    /// 按每页 9 种码制分页排版全部 26 种条码，支持自定义 Code128 和 QRCode 演示内容。
    /// </summary>
    /// <param name="code128Value">Code128 一维码的编码内容（例如 <c>AR-2026-001</c>）。</param>
    /// <param name="qrCodeText">QR 二维码的编码内容（支持中文与网址）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>包含全部 26 种条码对比图的 HTML 字节数组。</returns>
    public static async Task<byte[]> PrintProductCodesAsync(
        string code128Value = "AR-2026-001",
        string qrCodeText = "ArtsReport / AR-2026-001",
        CancellationToken cancellationToken = default)
    {
        // 第 1 步：创建空白文档并准备全部 26 种条码的合法示例数据。
        using Report report = new();
        report.Clear();

        var barcodeSamples = new Dictionary<BarcodeKind, string>
        {
            [BarcodeKind.Code128] = code128Value,
            [BarcodeKind.Code39] = "ABC123",
            [BarcodeKind.Code93] = "CODE93",
            [BarcodeKind.Ean13] = "690123456789",
            [BarcodeKind.Ean8] = "9638507",
            [BarcodeKind.UpcA] = "03600029145",
            [BarcodeKind.Interleaved2Of5] = "123456",
            [BarcodeKind.Codabar] = "A12345B",
            [BarcodeKind.DataMatrix] = "AR-DM-2026-001",
            [BarcodeKind.QrCode] = qrCodeText,
            [BarcodeKind.UpcE0] = "123455",
            [BarcodeKind.UpcE1] = "123455",
            [BarcodeKind.Supplement2] = "05",
            [BarcodeKind.Supplement5] = "52495",
            [BarcodeKind.Itf14] = "10012345000017",
            [BarcodeKind.Pharmacode] = "32767",
            [BarcodeKind.Gs1Code128] = "(01)09506000134352(10)LOT7(21)SN1",
            [BarcodeKind.Gs1DataBar] = "09506000134352",
            [BarcodeKind.Gs1DataMatrix] = "(01)09506000134352(10)LOT7(21)SN1",
            [BarcodeKind.Pdf417] = "订单 AR-2026-001",
            [BarcodeKind.Gs1DataBarExpanded] = "(01)09506000134352(10)LOT7",
            [BarcodeKind.Gs1DataBarExpandedStacked] = "(01)09506000134352(10)LOT7(21)SN1",
            [BarcodeKind.Gs1DataBarLimited] = "09506000134352",
            [BarcodeKind.Gs1DataBarStacked] = "09506000134352",
            [BarcodeKind.Gs1DataBarStackedOmnidirectional] = "09506000134352",
            [BarcodeKind.Gs1DataBarTruncated] = "09506000134352"
        };

        // 第 2 步：每页放置 9 种码制，左侧为码制名称，右侧为对应条码组件。
        foreach (KeyValuePair<BarcodeKind, string>[] pageEntries in barcodeSamples.Chunk(9))
        {
            var band = new ReportBand
            {
                Kind = ReportBandKind.ReportTitle,
                Height = pageEntries.Length * 28
            };

            for (int rowIndex = 0; rowIndex < pageEntries.Length; rowIndex++)
            {
                (BarcodeKind kind, string value) = pageEntries[rowIndex];
                double top = rowIndex * 28;
                bool isSquareMatrix = kind is BarcodeKind.QrCode or BarcodeKind.DataMatrix;
                bool isMultiRowMatrix = kind is BarcodeKind.Gs1DataMatrix
                    or BarcodeKind.Pdf417
                    or BarcodeKind.Gs1DataBarExpandedStacked
                    or BarcodeKind.Gs1DataBarStacked
                    or BarcodeKind.Gs1DataBarStackedOmnidirectional
                    or BarcodeKind.Gs1DataBarTruncated;

                band.Components.Add(new TextObject
                {
                    Name = $"Label_{kind}",
                    Text = kind.ToString(),
                    Top = top + 5,
                    Width = 48,
                    Height = 10
                });

                band.Components.Add(new BarcodeObject
                {
                    Name = $"Barcode_{kind}",
                    Kind = kind,
                    Value = value,
                    ShowText = !isSquareMatrix && !isMultiRowMatrix,
                    DataMatrixSize = kind == BarcodeKind.Gs1DataMatrix
                        ? DataMatrixSymbolSize.Rectangular
                        : DataMatrixSymbolSize.Auto,
                    Left = 50,
                    Top = top,
                    Width = isSquareMatrix ? 25 : 125,
                    Height = 25
                });
            }

            report.Document.Pages.Add(new ReportPage { Bands = [band] });
        }

        // 第 3 步：渲染输出对比页面。
        RenderResult result = await report.RenderAsync(RenderFormat.Html, cancellationToken).ConfigureAwait(false);
        return result.Content;
    }
}
