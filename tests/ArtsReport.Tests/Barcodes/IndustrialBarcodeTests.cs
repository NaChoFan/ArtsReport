using System.Security.Cryptography;
using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Serialization;
using SkiaSharp;

namespace ArtsReport.Tests.Barcodes;

/// <summary>核验 GS1、矩形 ECC 200 和 PDF417 的模块序列、模板、快照及成品几何。</summary>
public sealed class IndustrialBarcodeTests
{
    /// <summary>逐位对照已由独立解码器回读的冻结样本，避免纠错能力掩盖少量错误的模块。</summary>
    /// <param name="kind">条码类型。</param>
    /// <param name="text">待编码的原始字符。</param>
    /// <param name="size">ECC 200 尺寸策略。</param>
    /// <param name="level">PDF417 纠错级别。</param>
    /// <param name="width">预期矩阵宽度，线性码为零。</param>
    /// <param name="height">预期矩阵行数，线性码为零。</param>
    /// <param name="digest">每个模块转为零或一字节后的摘要。</param>
    [Theory]
    [InlineData(BarcodeKind.DataMatrix, "aaaaa", DataMatrixSymbolSize.Rectangular, 2, 18, 8, "6DEFD1632A8F45D7CC0D12B14C689217DEE2C2E23FB809060F9AE1F4ADF9ABDB")]
    [InlineData(BarcodeKind.DataMatrix, "aaaaaaaaaa", DataMatrixSymbolSize.Rectangular, 2, 32, 8, "17AC77C8344BB4F124CF1E30797D2D1FA46DC04A205492235E354D371313E554")]
    [InlineData(BarcodeKind.DataMatrix, "aaaaaaaaaaaaaaaa", DataMatrixSymbolSize.Rectangular, 2, 26, 12, "3143A0A4609ED3A1533D588F0FA0CD2E8213DB3077ED441146E5EA0ABCB060E4")]
    [InlineData(BarcodeKind.DataMatrix, "aaaaaaaaaaaaaaaaaaaaaa", DataMatrixSymbolSize.Rectangular, 2, 36, 12, "2F63BF876E41B816B46FAD510102EB523C07747529D1DE9F3A9443C258E39A58")]
    [InlineData(BarcodeKind.DataMatrix, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", DataMatrixSymbolSize.Rectangular, 2, 36, 16, "351F6F631F7AF2EEA2F74C2B6A0036F5C61517F0A671474A4DB8F31249AD3FE9")]
    [InlineData(BarcodeKind.DataMatrix, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", DataMatrixSymbolSize.Rectangular, 2, 48, 16, "AA4A239BEEE246239FA00D4743B4BE16334AE1077E3FF378E013760474742220")]
    [InlineData(BarcodeKind.Pdf417, "订单 AR-2026-001", DataMatrixSymbolSize.Auto, 0, 103, 33, "6F7B06EAD895B3201A47A4C0565061532C9D4DF2A7996E5E55CACE5691A276A5")]
    [InlineData(BarcodeKind.Pdf417, "订单 AR-2026-001", DataMatrixSymbolSize.Auto, 1, 103, 36, "B0BD0747E5127E789B0BA72E5EE3DA4CFA52E72756B0FBFA862F8FD788111AE7")]
    [InlineData(BarcodeKind.Pdf417, "订单 AR-2026-001", DataMatrixSymbolSize.Auto, 2, 103, 42, "7AA49A98295ECC087FB333EBDA29B0F818CA4B316FB3A090566675FC1FCBEFCA")]
    [InlineData(BarcodeKind.Pdf417, "订单 AR-2026-001", DataMatrixSymbolSize.Auto, 3, 120, 36, "13E4F0134428DF62493D4A5A72F48EEB0906499C96F1E0A915E1E2C113F34563")]
    [InlineData(BarcodeKind.Pdf417, "订单 AR-2026-001", DataMatrixSymbolSize.Auto, 4, 137, 39, "3C5D90356C17AD2627A9468C3BCEC17E6BF623CC859280EAC8D22914E53BF5CE")]
    [InlineData(BarcodeKind.Pdf417, "订单 AR-2026-001", DataMatrixSymbolSize.Auto, 5, 154, 51, "D0637FD558335452C7F46BBFD03E0CD4E7D1F863C31E71326594E89810DA9E07")]
    [InlineData(BarcodeKind.Pdf417, "订单 AR-2026-001", DataMatrixSymbolSize.Auto, 6, 188, 63, "CCC1BDFFE9287F2B489A97D122C1EBFDAF4DD17C8AB98BE94F942AC0B7B1E129")]
    [InlineData(BarcodeKind.Pdf417, "订单 AR-2026-001", DataMatrixSymbolSize.Auto, 7, 239, 84, "96BC7EB023E5CAD5716D8C0F9A5F8F2FAADA01CFCB9C74984E48CC1B210F6125")]
    [InlineData(BarcodeKind.Pdf417, "订单 AR-2026-001", DataMatrixSymbolSize.Auto, 8, 324, 108, "2779EC16FBF162A9721FD27BB0B5E6FAF89836EB01634EFFC9409AA4D63C71A4")]
    [InlineData(BarcodeKind.Gs1DataMatrix, "(01)09506000134352(10)LOT7(21)SN1", DataMatrixSymbolSize.Auto, 2, 20, 20, "62E142F5AC14914A22958144B0D79EA8A0BE882AFD030DA7F3E500B67EE9EE8D")]
    [InlineData(BarcodeKind.Gs1DataMatrix, "(01)09506000134352(10)LOT7(21)SN1", DataMatrixSymbolSize.Rectangular, 2, 36, 12, "1A79C50C57A6A49D2EC80B3728CE39DD0DB6A11AE4C8E669BC169B53CAEE07CD")]
    [InlineData(BarcodeKind.Gs1DataBar, "09506000134352", DataMatrixSymbolSize.Auto, 2, 0, 0, "BB7682BC47805D37961EE335A616E16E7248BAF074341E5121281C81197CD59E")]
    [InlineData(BarcodeKind.Gs1DataBar, "10012345000017", DataMatrixSymbolSize.Auto, 2, 0, 0, "4F8C07FF0BFCC372C90397E25F59F69722D036C6E3A32D06F8022BEEB224F2F5")]
    [InlineData(BarcodeKind.Gs1DataBar, "00000000000000", DataMatrixSymbolSize.Auto, 2, 0, 0, "24B25AEBC012E98AC9439E74CE3E4E6BDD06AC655DCB6822AB3FF4A44908EAAF")]
    [InlineData(BarcodeKind.Gs1DataBar, "99999999999997", DataMatrixSymbolSize.Auto, 2, 0, 0, "B2609313A3BC9730DDA94CEA57A94C421D3B9A3B6FEE0972254E30E87F27F2CB")]
    public void VerifiedImagesMatchModules(BarcodeKind kind, string text, DataMatrixSymbolSize size, int level, int width, int height, string digest)
    {
        BarcodeObject source = new() { Kind = kind, DataMatrixSize = size, Pdf417ErrorCorrection = level };
        BarcodeLayoutContent content = BarcodePatternGenerator.CreateContent(source, text);
        Assert.Null(content.DiagnosticMessage);
        Assert.Equal(width, content.MatrixSize);
        Assert.Equal(height, content.MatrixRows);
        Assert.Equal(digest, Convert.ToHexString(SHA256.HashData(content.Modules.Select(bit => (byte)(bit ? 1 : 0)).ToArray())));
        Assert.True(BarcodePngEncoder.TryEncode(content, out byte[] png));
        using SKBitmap bitmap = SKBitmap.Decode(png);
        if (width == 0)
        {
            Assert.Equal(96, content.Modules.Count);
            return;
        }
        int scale = bitmap.Width / (width + 8);
        Assert.Equal((height + 8) * scale, bitmap.Height);
        Assert.Equal(SKColors.White, bitmap.GetPixel(0, 0));
        for (int index = 0; index < content.Modules.Count; index++)
        {
            int x = (4 + index % width) * scale + scale / 2, y = (4 + index / width) * scale + scale / 2;
            Assert.Equal(content.Modules[index], bitmap.GetPixel(x, y).Red < 128);
        }
    }

    /// <summary>行列冲突、超长数据、未知 AI、错误 GTIN 与不合法配置都应停止生成图案。</summary>
    [Fact]
    public void InvalidValuesDoNotGenerateSymbols()
    {
        (BarcodeObject Code, string Text)[] cases =
        [
            (new() { Kind = BarcodeKind.DataMatrix, DataMatrixSize = DataMatrixSymbolSize.Rectangular }, new string('X', 50)),
            (new() { Kind = BarcodeKind.DataMatrix, DataMatrixSize = DataMatrixSymbolSize.Size8x18 }, "ABCDEF"),
            (new() { Kind = BarcodeKind.Gs1DataMatrix }, "(XX)321"),
            (new() { Kind = BarcodeKind.Gs1DataBar }, "09506000134353"),
            (new() { Kind = BarcodeKind.Gs1DataBar }, "(01)0950600013435"),
            (new() { Kind = BarcodeKind.Pdf417, Pdf417ErrorCorrection = 9 }, "X"),
            (new() { Kind = BarcodeKind.Pdf417, Pdf417Columns = 4, Pdf417Rows = 3 }, "123456789012345678901234567890"),
            (new() { Kind = BarcodeKind.Pdf417, Pdf417Rows = 90, Pdf417Columns = 11 }, "X"),
            (new() { Kind = BarcodeKind.Pdf417 }, new string('A', 1109))
        ];
        foreach (var (code, value) in cases)
        {
            BarcodeLayoutContent result = BarcodePatternGenerator.CreateContent(code, value);
            Assert.Empty(result.Modules);
            Assert.NotNull(result.DiagnosticMessage);
            Assert.False(BarcodePngEncoder.TryEncode(result, out _));
        }
    }

    /// <summary>同一个原生 FRX 在三种模板格式重开后，导出的矩阵高度、冻结模块和 GS1 原始正文保持一致。</summary>
    [Fact]
    public async Task NativeOptionsAndPreparedGeometryRoundTrip()
    {
        ReportTemplateService templates = new([new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer(), new FrxReportTemplateSerializer()]);
        string path = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "industrial-barcodes.frx");
        using FileStream file = File.OpenRead(path);
        ReportDocument document = await templates.LoadAsync(file, path);
        foreach (string name in new[] { "codes.artsreport.json", "codes.artsreport.xml", "codes.frx" })
        {
            using MemoryStream stream = new();
            await templates.SaveAsync(stream, name, document);
            stream.Position = 0;
            ReportDocument reopened = await templates.LoadAsync(stream, name);
            BarcodeObject[] codes = reopened.Pages[0].Bands[0].Components.Cast<BarcodeObject>().ToArray();
            Assert.Equal(new[] { BarcodeKind.DataMatrix, BarcodeKind.Gs1DataMatrix, BarcodeKind.Gs1DataBar, BarcodeKind.Pdf417 }, codes.Select(code => code.Kind));
            Assert.Equal(DataMatrixSymbolSize.Size8x32, codes[0].DataMatrixSize);
            Assert.Equal(DataMatrixSymbolSize.Size12x36, codes[1].DataMatrixSize);
            Assert.Equal((4, 9, 2), (codes[3].Pdf417Columns, codes[3].Pdf417Rows, codes[3].Pdf417ErrorCorrection));
        }

        using Report report = new();
        await report.LoadAsync(path);
        await report.PrepareAsync();
        BarcodeLayoutContent[] before = report.PreparedPages!.Pages[0].Bands[0].Components.Select(c => Assert.IsType<BarcodeLayoutContent>(c.Content)).ToArray();
        Assert.All(before, content => Assert.Null(content.DiagnosticMessage));
        using MemoryStream snapshot = new();
        await report.SavePreparedAsync(snapshot);
        snapshot.Position = 0;
        using Report loaded = new();
        await loaded.LoadPreparedAsync(snapshot);
        BarcodeLayoutContent[] after = loaded.PreparedPages!.Pages[0].Bands[0].Components.Select(c => Assert.IsType<BarcodeLayoutContent>(c.Content)).ToArray();
        Assert.Equal(before.Select(c => c.Value), after.Select(c => c.Value));
        Assert.Equal(before.Select(c => c.Kind), after.Select(c => c.Kind));
        Assert.Equal(new[] { (32, 8), (36, 12), (0, 0), (137, 27) }, after.Select(c => (c.MatrixSize, c.MatrixRows)));
        for (int i = 0; i < before.Length; i++) Assert.Equal(before[i].Modules, after[i].Modules);
        string html = Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content);
        Assert.Contains("viewBox=\"0 0 32 8\"", html);
        Assert.Contains("viewBox=\"0 0 36 12\"", html);
        Assert.Contains("viewBox=\"0 0 137 27\"", html);
    }
}
