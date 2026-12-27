using System.Text;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Serialization;
using System.Globalization;
using System.Xml.Linq;
using System.IO.Compression;
using System.Text.RegularExpressions;
using SkiaSharp;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Barcodes;

/// <summary>条码可变宽模块的最终快照与输出回归，不用取整后的整数条码替代请求比例。</summary>
public sealed class BarcodeWeightTests
{
    /// <summary>自编模块扩展夹具的加权宽度必须被各正式输出读取并无损二次保存。</summary>
    [Fact]
    public async Task FrozenWeightsRoundTripAcrossOutputs()
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes("<preparedreport><pages><ReportPage><DataBand><BarcodeObject Barcode='Code39' Text='frozen' Width='226.8' Height='75.6' ShowText='false' ArtsReport.BarcodeModules='101' ArtsReport.BarcodeModuleWidths='1,2.5,1'/></DataBand></ReportPage></pages></preparedreport>"));
        using Report report = new(); await report.LoadPreparedAsync(input);
        string svg = Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Svg)).Content);
        Assert.Contains("barcode-module", svg);
        byte[] png = (await report.RenderPreparedAsync(RenderFormat.Png)).Content;
        using MemoryStream output = new(); await report.SavePreparedAsync(output);
        Assert.Contains("ArtsReport.BarcodeModuleWidths=\"1,2.5,1\"", Encoding.UTF8.GetString(output.ToArray()));
        output.Position = 0; using Report loaded = new(); await loaded.LoadPreparedAsync(output);
        Assert.Equal(png, (await loaded.RenderPreparedAsync(RenderFormat.Png)).Content);
        Assert.Equal(svg, Encoding.UTF8.GetString((await loaded.RenderPreparedAsync(RenderFormat.Svg)).Content));
    }

    /// <summary>显式2～3及高精度非整数比例直接进入模块；既有比例3继续原整数模块/末尾间隔。</summary>
    [Theory]
    [InlineData(2)] [InlineData(2.5)] [InlineData(2.75)] [InlineData(2.00000001)] [InlineData(2.99999999)] [InlineData(3)]
    public async Task Code39RatioControlsExactGeometry(double ratio)
    {
        using Report report = await Create(ratio); var content = Content(report);
        if (ratio == 3) { Assert.Null(content.ModuleWidths); Assert.Equal(64, content.Modules.Count); return; }
        var weights = Assert.IsType<List<double>>(content.ModuleWidths);
        Assert.Equal(40, weights.Count); Assert.Equal(content.Modules.Count, weights.Count);
        Assert.Equal(new[] { 1d, ratio, 1, 1, ratio, 1, ratio, 1, 1, 1 }, weights.Take(10));
        Assert.Equal(4 * (7 + 3 * ratio), BarcodeModuleMetrics.GetTotalWidth(content), 8);
        foreach (var format in new[] { "json", "xml", "frx" })
        {
            using Report restored = await Report.FromStringAsync(await report.SaveToStringAsync("d." + format));
            Assert.Equal(ratio, ((BarcodeObject)restored.Document.Pages[0].Bands[0].Components[0]).Code39WideBarRatio);
            await restored.PrepareAsync(); Assert.Equal(weights, Content(restored).ModuleWidths);
        }
        using MemoryStream frozen = new(); await report.SavePreparedAsync(frozen); frozen.Position = 0;
        using Report reopened = new(); await reopened.LoadPreparedAsync(frozen);
        Assert.Equal(weights, Content(reopened).ModuleWidths); Assert.NotSame(weights, Content(reopened).ModuleWidths);
    }

    /// <summary>加权条码每一黑白段实际进入PNG/PDF生产像素，不能仍按Modules.Count等分宽度。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task WeightedRasterMatchesEveryModule(bool pdf)
    {
        using Report report = await Create(2.5); var content = Content(report); var component = report.PreparedPages!.Pages[0].Bands[0].Components[0];
        double units = pdf ? 72d / 25.4 : 96d / 25.4; int width = (int)(BarcodeModuleMetrics.GetTotalWidth(content) * 8);
        component.Bounds = new(12 / units, 12 / units, width / units, 60 / units);
        using var bitmap = await BarcodeRasterTests.Raster(component, pdf, width + 24, 84, units);
        double position = 0;
        for (int index = 0; index < content.Modules.Count; index++)
        {
            double weight = content.ModuleWidths![index]; int x = 12 + (int)Math.Floor((position + weight / 2) * 8);
            Assert.Equal(content.Modules[index], bitmap.GetPixel(x, 42).Red < 128); position += weight;
        }
    }

    /// <summary>HTML与SVG输出同一精确黑条边界；Office实际嵌入的PNG也必须与逐模块验证的编码器字节一致。</summary>
    [Fact]
    public async Task MarkupAndOfficeUseWeightedModules()
    {
        using Report report = await Create(2.5); var content = Content(report); double total = BarcodeModuleMetrics.GetTotalWidth(content);
        string html = Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Html)).Content);
        var htmlSvg = XElement.Parse(Regex.Match(html, "<svg[\\s\\S]*?</svg>").Value);
        Assert.Equal($"0 0 {total.ToString(CultureInfo.InvariantCulture)} 64", (string?)htmlSvg.Attribute("viewBox"));
        var htmlBars = htmlSvg.Elements("rect").Where(element => element.Attribute("x") is not null).ToArray();
        var svg = XElement.Parse(Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Svg)).Content)); XNamespace ns = "http://www.w3.org/2000/svg";
        var fragment = Assert.Single(svg.Descendants(ns + "svg").Where(element => (string?)element.Attribute("class") == "barcode-vector"));
        var bars = fragment.Elements(ns + "rect").ToArray(); Assert.Equal(htmlBars.Length, bars.Length);
        int dark = 0; double left = 0, width = Number(fragment, "width");
        for (int index = 0; index < content.Modules.Count; index++)
        {
            double weight = content.ModuleWidths![index];
            if (content.Modules[index])
            {
                Assert.Equal(left, Number(htmlBars[dark], "x"), 9); Assert.Equal(weight, Number(htmlBars[dark], "width"), 9);
                Assert.Equal(left / total * width, Number(bars[dark], "x"), 8); Assert.Equal(weight / total * width, Number(bars[dark], "width"), 8); dark++;
            }
            left += weight;
        }
        Assert.True(BarcodePngEncoder.TryEncode(content, out byte[] encoded)); using SKBitmap bitmap = SKBitmap.Decode(encoded);
        int scale = (int)Math.Clamp(600 / (total + 20), 1, 4); left = 0;
        for (int index = 0; index < content.Modules.Count; index++)
        {
            double weight = content.ModuleWidths![index];
            Assert.Equal(content.Modules[index], bitmap.GetPixel((int)Math.Floor((10 + left + weight / 2) * scale), 30 * scale).Red < 128); left += weight;
        }
        foreach (var format in new[] { RenderFormat.Docx, RenderFormat.Xlsx })
        {
            using MemoryStream bytes = new((await report.RenderPreparedAsync(format)).Content); using ZipArchive archive = new(bytes);
            bool matched = false;
            foreach (var entry in archive.Entries.Where(entry => entry.FullName.EndsWith(".png", StringComparison.Ordinal)))
            {
                using var image = entry.Open(); using MemoryStream actual = new(); await image.CopyToAsync(actual); matched |= encoded.SequenceEqual(actual.ToArray());
            }
            Assert.True(matched, $"{format}没有嵌入已验证的加权PNG。");
        }
    }

    /// <summary>不合法权重在正式读取时定位到对象，并保留原准备缓存。</summary>
    [Theory]
    [InlineData("")] [InlineData("1,2")] [InlineData("1,2,3,4")] [InlineData("1,2,")] [InlineData("1,,1")]
    [InlineData("1,0,1")] [InlineData("1,-1,1")] [InlineData("1,NaN,1")] [InlineData("1,Infinity,1")]
    [InlineData("1,1e-7,1")] [InlineData("1,1000001,1")]
    public async Task InvalidSnapshotWeightsPreserveCache(string weights)
    {
        using Report report = await Create(2.5); var cache = report.PreparedPages;
        using MemoryStream bad = new(Encoding.UTF8.GetBytes($"<preparedreport>\n<pages><ReportPage><DataBand>\n<BarcodeObject Name='BadWeights' Barcode='Code39' Text='AB' ArtsReport.BarcodeModules='101' ArtsReport.BarcodeModuleWidths='{weights}'/></DataBand></ReportPage></pages></preparedreport>"));
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => report.LoadPreparedAsync(bad)); Assert.Equal("BadWeights", error.Data["FpxObjectName"]); Assert.Same(cache, report.PreparedPages);
    }

    /// <summary>公开模型拒绝NaN/越界比例，FRX显式坏值也不能静默回退为3。</summary>
    [Theory]
    [InlineData(double.NaN)] [InlineData(double.PositiveInfinity)] [InlineData(1.99)] [InlineData(3.01)]
    public void CoreRejectsInvalidRatio(double ratio) => Assert.Throws<ArgumentOutOfRangeException>(() => new BarcodeObject { Code39WideBarRatio = ratio });

    /// <summary>手工损坏快照不能在某一输出里退回等宽，准备保存失败不改宿主流。</summary>
    [Fact]
    public async Task CorruptWidthsNeverFallBackToUniform()
    {
        using Report report = await Create(2.5); Content(report).ModuleWidths = [1, 2];
        foreach (var format in new[] { RenderFormat.Png, RenderFormat.Pdf, RenderFormat.Svg, RenderFormat.Html })
            await Assert.ThrowsAsync<ReportRenderingException>(() => report.RenderPreparedAsync(format));
        using MemoryStream output = new(); output.WriteByte(42); await Assert.ThrowsAsync<InvalidDataException>(() => report.SavePreparedAsync(output)); Assert.Equal(new byte[] { 42 }, output.ToArray());
        Assert.False(BarcodePngEncoder.TryEncode(Content(report), out _));
    }

    /// <summary>原生显式比例与隐藏偏好可保留；缺省仍3而不是暗改旧FRX。</summary>
    [Theory]
    [InlineData("Barcode.WideBarRatio='NaN'")] [InlineData("Barcode.WideBarRatio='1'")]
    [InlineData("Barcode.WideBarRatio='2.5' ArtsReport.Code39WideBarRatio='2.75'")]
    public async Task FrxRejectsInvalidRatio(string attributes)
    {
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => Report.FromStringAsync($"<Report><ReportPage><ReportTitleBand><BarcodeObject Name='Ratio' Barcode='Code39' Text='AB' {attributes}/></ReportTitleBand></ReportPage></Report>"));
        Assert.Contains("FRX_CODE39_RATIO_", error.Message); Assert.Contains("Ratio", error.Message); Assert.Contains("行", error.Message);
    }

    private static double Number(XElement element, string name) => double.Parse(element.Attribute(name)!.Value, CultureInfo.InvariantCulture);
    private static BarcodeLayoutContent Content(Report report) => (BarcodeLayoutContent)report.PreparedPages!.Pages[0].Bands[0].Components[0].Content!;
    private static async Task<Report> Create(double ratio)
    {
        Report report = await Report.FromStringAsync("{\"pages\":[{}]}"); report.Document.Pages[0].Bands.Add(new() { Kind = ReportBandKind.ReportTitle, Height = 40,
            Components = [new BarcodeObject { Kind = BarcodeKind.Code39, Value = "AB", Width = 60, Height = 20, ShowText = false, Code39WideBarRatio = ratio }] });
        await report.PrepareAsync(); return report;
    }

    /// <summary>二维码不能通过权重扩展被拉成非标准矩阵；写出失败不触碰流。</summary>
    [Fact]
    public async Task QrNeverAcceptsOneDimensionalWeights()
    {
        using Report report = await Create(2.5); var content = Content(report);
        content.Kind = BarcodeKind.QrCode; content.Modules = [true, false, false, true]; content.MatrixSize = 2; content.ModuleWidths = [1, 1, 1, 1];
        foreach (var format in new[] { RenderFormat.Png, RenderFormat.Pdf, RenderFormat.Svg, RenderFormat.Html })
            await Assert.ThrowsAsync<ReportRenderingException>(() => report.RenderPreparedAsync(format));
        using MemoryStream output = new(); output.WriteByte(42); await Assert.ThrowsAsync<InvalidDataException>(() => report.SavePreparedAsync(output)); Assert.Equal(new byte[] { 42 }, output.ToArray());
        using var input = new MemoryStream(Encoding.UTF8.GetBytes("<preparedreport><pages><ReportPage><DataBand><BarcodeObject Barcode='QR Code' Text='X' ArtsReport.BarcodeModules='1001' ArtsReport.BarcodeMatrixSize='2' ArtsReport.BarcodeModuleWidths='1,1,1,1'/></DataBand></ReportPage></pages></preparedreport>"));
        using Report rejected = new(); await Assert.ThrowsAsync<InvalidDataException>(() => rejected.LoadPreparedAsync(input));
    }

    /// <summary>空模块的未声明/显式空权重保持区别，不能凭空生成等宽数据。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task EmptyWeightsPreserveNullVsEmpty(bool declared)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes($"<preparedreport><pages><ReportPage><DataBand><BarcodeObject Barcode='Code39' Text='' ArtsReport.BarcodeModules='' {(declared ? "ArtsReport.BarcodeModuleWidths=''" : "")}/></DataBand></ReportPage></pages></preparedreport>"));
        using Report report = new(); await report.LoadPreparedAsync(input);
        using MemoryStream output = new(); await report.SavePreparedAsync(output); output.Position = 0;
        using Report loaded = new(); await loaded.LoadPreparedAsync(output);
        if (declared) Assert.Empty(Assert.IsType<List<double>>(Content(loaded).ModuleWidths)); else Assert.Null(Content(loaded).ModuleWidths);
    }

    /// <summary>非活动Code39偏好及设计器撤销/重做/三格式保存均保留精确比例。</summary>
    [Fact]
    public async Task PreferenceAndDesignerHistoryPreserveRatio()
    {
        using Report report = await Create(2.5); var source = (BarcodeObject)report.Document.Pages[0].Bands[0].Components[0]; source.Kind = BarcodeKind.Code128;
        using Report restored = await Report.FromStringAsync(await report.SaveToStringAsync("d.frx"));
        Assert.Equal(2.5, ((BarcodeObject)restored.Document.Pages[0].Bands[0].Components[0]).Code39WideBarRatio); await restored.PrepareAsync(); Assert.Null(Content(restored).ModuleWidths);
        source.Kind = BarcodeKind.Code39; DesignerState state = new(); await state.OpenTemplateAsync(await report.SaveToStringAsync("d.json"), "d.json"); Assert.Null(state.ErrorMessage);
        state.CaptureEditSnapshot(); ((BarcodeObject)state.Report.Pages[0].Bands[0].Components[0]).Code39WideBarRatio = 2.75; state.MarkChanged();
        await state.UndoAsync(); Assert.Equal(2.5, ((BarcodeObject)state.Report.Pages[0].Bands[0].Components[0]).Code39WideBarRatio);
        await state.RedoAsync(); Assert.Equal(2.75, ((BarcodeObject)state.Report.Pages[0].Bands[0].Components[0]).Code39WideBarRatio);
        foreach (string format in new[] { "json", "xml", "frx" })
        {
            using Report reopened = await Report.FromStringAsync(await state.SaveTemplateAsync("d." + format));
            Assert.Equal(2.75, ((BarcodeObject)reopened.Document.Pages[0].Bands[0].Components[0]).Code39WideBarRatio);
        }
    }

    /// <summary>比例与Mod-43必须可以同时使用，不能在新增宽度路径漏掉校验字符。</summary>
    [Fact]
    public async Task RatioAndChecksumComposeWithoutReencodingOnLoad()
    {
        using Report report = await Create(2.5); ((BarcodeObject)report.Document.Pages[0].Bands[0].Components[0]).Code39CalculateChecksum = true; await report.PrepareAsync();
        using Report expected = await Create(2.5); ((BarcodeObject)expected.Document.Pages[0].Bands[0].Components[0]).Value = "ABL"; await expected.PrepareAsync();
        Assert.Equal(Content(expected).Modules, Content(report).Modules); Assert.Equal(Content(expected).ModuleWidths, Content(report).ModuleWidths);
        Assert.Equal("AB", Content(report).Value); Assert.Equal(72.5, BarcodeModuleMetrics.GetTotalWidth(Content(report)));
        using MemoryStream output = new(); await report.SavePreparedAsync(output); output.Position = 0;
        using Report loaded = new(); await loaded.LoadPreparedAsync(output);
        Assert.Equal(Content(report).ModuleWidths, Content(loaded).ModuleWidths); Assert.Equal("AB", Content(loaded).Value);
    }
}
