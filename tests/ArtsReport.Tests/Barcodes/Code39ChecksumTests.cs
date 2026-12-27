using System.Text.Json;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Rendering;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Barcodes;

/// <summary>Code39显式Mod-43校验及非法字符防错；不把非整数宽窄比或完整原生缺省迁移记作完成。</summary>
public sealed class Code39ChecksumTests
{
    /// <summary>校验字符使用独立已知向量；最终文字不附加校验字符，但模块必须等于原文加正确校验字符的编码。</summary>
    [Theory]
    [InlineData("AB", "L")]
    [InlineData("CODE39", "W")]
    [InlineData("HELLO", "B")]
    [InlineData("0123456789", "2")]
    [InlineData("CODE 39", "R")]
    [InlineData("-$", "W")]
    public async Task ExplicitChecksumChangesModulesNotFinalValue(string value, string checksum)
    {
        using Report expected = await Create(value + checksum, false); await expected.PrepareAsync();
        using Report report = await Create(value, true); await report.PrepareAsync();
        var content = Content(report); Assert.Null(content.DiagnosticMessage); Assert.Equal(value, content.Value);
        Assert.Equal(Content(expected).Modules, content.Modules);
    }

    /// <summary>非法字符或嵌入起止符不得被删掉后继续打印另一个有效业务编码。</summary>
    [Theory]
    [InlineData("AB中CD")] [InlineData("AB*CD")] [InlineData("AB\nCD")]
    [InlineData("AB🙂CD")] [InlineData("AB\u0001CD")]
    [InlineData("ABſCD")]
    public async Task InvalidDataNeverPrintsFilteredBarcode(string value)
    {
        using Report report = await Create(value, false); await report.PrepareAsync();
        Assert.Equal(value, Content(report).Value); Assert.Empty(Content(report).Modules); Assert.False(string.IsNullOrEmpty(Content(report).DiagnosticMessage));
    }

    private static Task<Report> Create(string value, bool checksum) => Report.FromStringAsync("{\"pages\":[{\"bands\":[{\"kind\":\"ReportTitle\",\"height\":40,\"components\":[{\"$type\":\"barcode\",\"kind\":\"Code39\",\"width\":60,\"height\":30,\"value\":"
        + JsonSerializer.Serialize(value) + ",\"code39CalculateChecksum\":" + (checksum ? "true" : "false") + "}]}]}]}");
    private static BarcodeLayoutContent Content(Report report) => Assert.IsType<BarcodeLayoutContent>(report.PreparedPages!.Pages[0].Bands[0].Components[0].Content);

    /// <summary>三格式明确保存true/false，FRX显式写出校验属性；准备快照不重算校验字符，PNG/SVG往返相同。</summary>
    [Theory]
    [InlineData("json", false)] [InlineData("json", true)]
    [InlineData("xml", false)] [InlineData("xml", true)]
    [InlineData("frx", false)] [InlineData("frx", true)]
    public async Task TemplatesAndPreparedResultsPreserveChecksum(string format, bool checksum)
    {
        using Report report = await Create("CODE39", checksum);
        string text = await report.SaveToStringAsync("database." + format);
        if (format == "frx") Assert.Contains($"Barcode.CalcCheckSum=\"{checksum.ToString().ToLowerInvariant()}\"", text);
        using Report loaded = await Report.FromStringAsync(text);
        Assert.Equal(checksum, ((BarcodeObject)loaded.Document.Pages[0].Bands[0].Components[0]).Code39CalculateChecksum);
        await report.PrepareAsync(); await loaded.PrepareAsync();
        Assert.Equal(Content(report).Modules, Content(loaded).Modules);
        byte[] png = (await loaded.RenderPreparedAsync(RenderFormat.Png)).Content;
        byte[] svg = (await loaded.RenderPreparedAsync(RenderFormat.Svg)).Content;
        using MemoryStream prepared = new(); await loaded.SavePreparedAsync(prepared); prepared.Position = 0;
        using Report frozen = new(); await frozen.LoadPreparedAsync(prepared);
        Assert.Equal(Content(loaded).Modules, Content(frozen).Modules);
        Assert.Equal(png, (await frozen.RenderPreparedAsync(RenderFormat.Png)).Content);
        Assert.Equal(svg, (await frozen.RenderPreparedAsync(RenderFormat.Svg)).Content);
    }

    /// <summary>原生显式CalcCheckSum映射，旧未声明维持false；不把本阶段冒充原生true缺省/比例迁移。</summary>
    [Theory]
    [InlineData("", false)] [InlineData("Barcode.CalcCheckSum='true'", true)] [InlineData("Barcode.CalcCheckSum='false'", false)]
    public async Task ExplicitNativeSettingIsMappedWithoutChangingLegacyDefault(string attributes, bool expected)
    {
        using Report report = await Report.FromStringAsync(Frx(attributes));
        Assert.Equal(expected, ((BarcodeObject)report.Document.Pages[0].Bands[0].Components[0]).Code39CalculateChecksum);
        await report.PrepareAsync(); using Report baseline = await Create(expected ? "ABL" : "AB", false); await baseline.PrepareAsync();
        Assert.Equal(Content(baseline).Modules, Content(report).Modules);
    }

    /// <summary>坏值与矛盾声明不能回退为false并悄悄改变可扫描内容，错误包含属性/对象定位。</summary>
    [Theory]
    [InlineData("Barcode.CalcCheckSum='perhaps'", "FRX_CODE39_CHECKSUM_INVALID")]
    [InlineData("ArtsReport.Code39CalculateChecksum=''", "FRX_CODE39_CHECKSUM_INVALID")]
    [InlineData("Barcode.CalcCheckSum='true' ArtsReport.Code39CalculateChecksum='false'", "FRX_CODE39_CHECKSUM_CONFLICT")]
    public async Task MalformedAndConflictingFlagsAreRejected(string attributes, string code)
    {
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => Report.FromStringAsync(Frx(attributes)));
        Assert.Contains(code, error.Message); Assert.Contains("Code", error.Message); Assert.Contains("行", error.Message);
    }

    /// <summary>其他编码不错误套用Code39校验，但切换编码时的偏好可以经FRX保留。</summary>
    [Fact]
    public async Task OtherKindsIgnoreButRetainCode39Preference()
    {
        using Report report = await Create("AB", true); ((BarcodeObject)report.Document.Pages[0].Bands[0].Components[0]).Kind = BarcodeKind.Code128;
        await report.PrepareAsync(); using Report baseline = await Create("AB", false); ((BarcodeObject)baseline.Document.Pages[0].Bands[0].Components[0]).Kind = BarcodeKind.Code128;
        await baseline.PrepareAsync(); Assert.Equal(Content(baseline).Modules, Content(report).Modules);
        string frx = await report.SaveToStringAsync("database.frx"); Assert.Contains("ArtsReport.Code39CalculateChecksum", frx); Assert.DoesNotContain("Barcode.CalcCheckSum", frx);
        using Report reopened = await Report.FromStringAsync(frx); Assert.True(((BarcodeObject)reopened.Document.Pages[0].Bands[0].Components[0]).Code39CalculateChecksum);
    }

    /// <summary>设计器沿既有JSON快照撤销/重做及三格式保存，无需另建历史字段或让设置丢失。</summary>
    [Fact]
    public async Task DesignerUndoRedoAndSaveKeepChecksum()
    {
        using Report report = await Create("AB", false); DesignerState state = new(); await state.OpenTemplateAsync(await report.SaveToStringAsync("d.json"), "d.json");
        Assert.Null(state.ErrorMessage); var barcode = (BarcodeObject)state.Report.Pages[0].Bands[0].Components[0];
        state.CaptureEditSnapshot(); barcode.Code39CalculateChecksum = true; state.MarkChanged(); await state.UndoAsync();
        Assert.False(((BarcodeObject)state.Report.Pages[0].Bands[0].Components[0]).Code39CalculateChecksum); await state.RedoAsync();
        Assert.True(((BarcodeObject)state.Report.Pages[0].Bands[0].Components[0]).Code39CalculateChecksum);
        foreach (string format in new[] { "json", "xml", "frx" })
        {
            using Report reopened = await Report.FromStringAsync(await state.SaveTemplateAsync("d." + format));
            Assert.True(((BarcodeObject)reopened.Document.Pages[0].Bands[0].Components[0]).Code39CalculateChecksum);
        }
    }

    private static string Frx(string attributes) => $"<Report><ReportPage><ReportTitleBand Height='151.2'><BarcodeObject Name='Code' Barcode='Code39' Text='AB' Width='226.8' Height='113.4' {attributes}/></ReportTitleBand></ReportPage></Report>";

    /// <summary>新增校验字符对应的所有模块实际进入PNG/PDF生产绘制，不只比较内存数组或往返非空。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ChecksumReachesActualRaster(bool pdf)
    {
        using Report report = await Create("AB", true); ((BarcodeObject)report.Document.Pages[0].Bands[0].Components[0]).ShowText = false;
        await report.PrepareAsync(); var component = report.PreparedPages!.Pages[0].Bands[0].Components[0]; var content = Content(report);
        double units = pdf ? 72d / 25.4 : 96d / 25.4; int width = content.Modules.Count * 4;
        component.Bounds = new(12 / units, 12 / units, width / units, 60 / units);
        using var bitmap = await BarcodeRasterTests.Raster(component, pdf, width + 24, 84, units);
        for (int index = 0; index < content.Modules.Count; index++) Assert.Equal(content.Modules[index], bitmap.GetPixel(12 + index * 4 + 2, 42).Red < 128);
    }
}
