using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Compatibility.Fpx;

/// <summary>条码准备快照往返；产品模块扩展不冒充FastReport商业版原生编码参数已全部适配。</summary>
public sealed class FpxBarcodeTests
{
    /// <summary>正式Prepare保存后从无模板新实例重开，四种条码的最终模块/值及实际输出完全相同。</summary>
    [Theory]
    [InlineData(BarcodeKind.Code128, false)] [InlineData(BarcodeKind.Code128, true)]
    [InlineData(BarcodeKind.Code39, false)] [InlineData(BarcodeKind.Code39, true)]
    [InlineData(BarcodeKind.Ean13, false)] [InlineData(BarcodeKind.Ean13, true)]
    [InlineData(BarcodeKind.QrCode, false)] [InlineData(BarcodeKind.QrCode, true)]
    public async Task PreparedBarcodeRoundTripsFinalModules(BarcodeKind kind, bool showText)
    {
        using Report report = await Report.FromStringAsync("{\"name\":\"条码快照\",\"pages\":[{\"name\":\"P\"}]}");
        report.Document.Pages[0].Bands.Add(new() { Name = "B", Kind = ReportBandKind.ReportTitle, Height = 50,
            Components = [new BarcodeObject { Name = "Code", Kind = kind, Value = kind == BarcodeKind.Ean13 ? "6901234567892" : "HIS-20261028",
                Left = 3, Top = 2, Width = 60, Height = 30, ShowText = showText, Foreground = "#AA0022", FontFamily = "Arial", FontSize = 11.25,
                BorderLines = ReportBorderLines.Bottom, BorderWidth = 1.23456789, Bold = true }] });
        await report.PrepareAsync(); var originalComponent = report.PreparedPages!.Pages[0].Bands[0].Components[0];
        var expected = Assert.IsType<BarcodeLayoutContent>(originalComponent.Content);
        Assert.Null(expected.DiagnosticMessage); Assert.NotEmpty(expected.Modules);
        byte[] html = (await report.RenderPreparedAsync(RenderFormat.Html)).Content;
        byte[] png = (await report.RenderPreparedAsync(RenderFormat.Png)).Content;
        byte[] svg = (await report.RenderPreparedAsync(RenderFormat.Svg)).Content;
        // 成功保存不得重新Prepare模板或重算条码。
        ((BarcodeObject)report.Document.Pages[0].Bands[0].Components[0]).Value = "CHANGED-AFTER-PREPARE";
        using MemoryStream output = new(); await output.WriteAsync(new byte[] { 42, 43 }); await report.SavePreparedAsync(output);
        Assert.True(output.CanWrite); Assert.Equal(42, output.ToArray()[0]); output.Position = 2;
        using Report loaded = new(); await loaded.LoadPreparedAsync(output); Assert.True(output.CanRead);
        var component = loaded.PreparedPages!.Pages[0].Bands[0].Components[0];
        var actual = Assert.IsType<BarcodeLayoutContent>(component.Content);
        Assert.Equal(nameof(BarcodeObject), component.ComponentKind); Assert.Equal(expected.Kind, actual.Kind); Assert.Equal(expected.Value, actual.Value);
        Assert.Equal(expected.Modules, actual.Modules); Assert.NotSame(expected.Modules, actual.Modules); Assert.Equal(expected.MatrixSize, actual.MatrixSize);
        Assert.Equal(expected.ShowText, actual.ShowText); Assert.Equal(expected.DiagnosticMessage, actual.DiagnosticMessage);
        Assert.Equal(originalComponent.BorderWidth, component.BorderWidth); Assert.Equal(originalComponent.FontSize, component.FontSize);
        Assert.Equal(html, (await loaded.RenderPreparedAsync(RenderFormat.Html)).Content);
        Assert.Equal(png, (await loaded.RenderPreparedAsync(RenderFormat.Png)).Content);
        Assert.Equal(svg, (await loaded.RenderPreparedAsync(RenderFormat.Svg)).Content);
        foreach (var format in new[] { RenderFormat.Pdf, RenderFormat.Xlsx, RenderFormat.Docx, RenderFormat.Csv }) Assert.NotEmpty((await loaded.RenderPreparedAsync(format)).Content);
        using MemoryStream again = new(); await loaded.SavePreparedAsync(again); again.Position = 0;
        using Report twice = new(); await twice.LoadPreparedAsync(again);
        Assert.Equal(actual.Modules, ((BarcodeLayoutContent)twice.PreparedPages!.Pages[0].Bands[0].Components[0].Content!).Modules);
        output.Position = 2; var xml = XDocument.Load(output); var node = Assert.Single(xml.Descendants("BarcodeObject"));
        Assert.Equal(expected.Value, (string?)node.Attribute("Text")); Assert.NotNull(node.Attribute("ArtsReport.BarcodeModules"));
        Assert.Null(node.Attribute("Expression")); Assert.Null(node.Attribute("DataColumn"));
    }

    /// <summary>别名最终差量优先；正文方括号/控制字段均不触发求值，未打印原型对象不复制。</summary>
    [Fact]
    public async Task AliasKeepsLiteralAndExactFrozenBits()
    {
        using var input = Input("""
            <preparedreport><pages><p><b Top="7.56"><c Name="Frozen" Text="[Items.Code]" ArtsReport.BarcodeModules="01001" Visible="false"/></b></p></pages>
            <sourcepages><ReportPage Name="P"><DataBand Name="B"><BarcodeObject Name="Code" Barcode="Code128" Text="old" Expression="throw" DataColumn="NoQuery"
            Left="3.78" Width="37.8" Height="18.9" ArtsReport.BarcodeModules="111" ShowText="false"/>
            <BarcodeObject Name="NotPrinted"/></DataBand></ReportPage></sourcepages>
            <dictionary><p name="Page0"/><b name="Page0.B"/><c name="Page0.Code"/></dictionary></preparedreport>
            """);
        var restored = await new FpxPreparedLayoutReader().ReadAsync(input);
        var component = Assert.Single(restored.Layout.Pages[0].Bands[0].Components);
        var content = Assert.IsType<BarcodeLayoutContent>(component.Content);
        Assert.Equal("[Items.Code]", content.Value); Assert.Equal(new[] { false, true, false, false, true }, content.Modules);
        Assert.Equal(11, component.Bounds.Left, 8); Assert.Equal(12, component.Bounds.Top, 8); Assert.False(component.IsVisible); Assert.False(content.ShowText);
    }

    /// <summary>原生参数缺少最终模块时仍拒绝，产品未知能力/坏值同样不能悄悄降级。</summary>
    [Theory]
    [InlineData("Barcode='Code128' Text='A'", "")]
    [InlineData("Barcode='Code39' Text='A' Barcode.CalcCheckSum='true'", "")]
    [InlineData("Barcode='PDF417' Text='A' ArtsReport.BarcodeModules='101'", "")]
    [InlineData("Barcode='Code128' Text='A' ArtsReport.BarcodeModules='10x'", "")]
    [InlineData("Barcode='Code128' Text='A' ArtsReport.BarcodeModules='10 1'", "")]
    [InlineData("Barcode='Code128' ArtsReport.BarcodeModules='101'", "")]
    [InlineData("Barcode='Code128' Text='A' ArtsReport.BarcodeModules='101' ArtsReport.BarcodeMatrixSize='1'", "")]
    [InlineData("Barcode='QR Code' Text='A' ArtsReport.BarcodeModules='101' ArtsReport.BarcodeMatrixSize='2'", "")]
    [InlineData("Barcode='QR Code' Text='A' ArtsReport.BarcodeModules='101'", "")]
    [InlineData("Barcode='Code128' Text='A' ArtsReport.BarcodeModules='101' ArtsReport.BarcodeMatrixSize='-1'", "")]
    [InlineData("Barcode='Code128' Text='A' ArtsReport.BarcodeModules='101' ArtsReport.BarcodeMatrixSize='1.0'", "")]
    [InlineData("Barcode='Code128' Text='A' ArtsReport.BarcodeModules='101' ShowText='maybe'", "")]
    [InlineData("Barcode='Code128' Text='A' ArtsReport.BarcodeModules='101' Angle='90'", "")]
    [InlineData("Barcode='Code128' Text='A' ArtsReport.BarcodeModules='101' Border.Style='Dash'", "")]
    [InlineData("Barcode='Code128' Text='A' ArtsReport.BarcodeModules='101'", "<PictureObject/>")]
    public async Task RejectsUnmappedAndMalformedBarcodes(string attributes, string children)
    {
        using var input = Input($"<preparedreport>\n<pages><ReportPage><DataBand>\n<BarcodeObject Name='BadCode' {attributes}>{children}</BarcodeObject></DataBand></ReportPage></pages></preparedreport>");
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedLayoutReader().ReadAsync(input));
        Assert.Equal("BadCode", error.Data["FpxObjectName"]); Assert.True(Convert.ToInt32(error.Data["FpxLineNumber"]) >= 3);
    }

    /// <summary>空模块的诊断包括空字符串/未声明区别均保留，不能为了保存成功重新生成伪条码。</summary>
    [Theory]
    [InlineData(null)] [InlineData("")] [InlineData("无法编码 <字符>\r\n请检查")]
    public async Task EmptyModuleDiagnosticsRoundTrip(string? diagnostic)
    {
        string attribute = diagnostic is null ? "" : new XAttribute("ArtsReport.BarcodeDiagnostic", diagnostic).ToString();
        using var input = Input($"<preparedreport><pages><ReportPage><DataBand><BarcodeObject Barcode='QR Code' Text='[literal]' ArtsReport.BarcodeModules='' {attribute}/></DataBand></ReportPage></pages></preparedreport>");
        using Report report = new(); await report.LoadPreparedAsync(input);
        using MemoryStream output = new(); await report.SavePreparedAsync(output); output.Position = 0;
        using Report loaded = new(); await loaded.LoadPreparedAsync(output);
        var actual = Assert.IsType<BarcodeLayoutContent>(loaded.PreparedPages!.Pages[0].Bands[0].Components[0].Content);
        Assert.Empty(actual.Modules); Assert.Equal(diagnostic, actual.DiagnosticMessage); Assert.Equal("[literal]", actual.Value); Assert.Equal(0, actual.MatrixSize);
    }

    /// <summary>限额先于目标模块数组构造；写出失败不能触碰宿主输出，加载失败也不能覆盖旧缓存。</summary>
    [Fact]
    public async Task ModuleLimitsAndBadShapePreserveStreamAndCache()
    {
        using var initial = Input("<preparedreport><pages><ReportPage><DataBand><BarcodeObject Name='Good' Barcode='Code128' Text='frozen' ArtsReport.BarcodeModules='101'/></DataBand></ReportPage></pages></preparedreport>");
        using Report report = new(); await report.LoadPreparedAsync(initial); var cache = report.PreparedPages;
        using var tooLarge = Input($"<preparedreport><pages><ReportPage><DataBand><BarcodeObject Name='Huge' Barcode='Code128' Text='A' ArtsReport.BarcodeModules='{new string('1', 1_000_001)}'/></DataBand></ReportPage></pages></preparedreport>");
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => report.LoadPreparedAsync(tooLarge));
        Assert.Equal("Huge", error.Data["FpxObjectName"]); Assert.Same(cache, report.PreparedPages);
        var content = Assert.IsType<BarcodeLayoutContent>(cache!.Pages[0].Bands[0].Components[0].Content);
        content.Modules = Enumerable.Repeat(true, 1_000_001).ToList();
        using MemoryStream output = new(); output.WriteByte(42);
        await Assert.ThrowsAsync<InvalidDataException>(() => report.SavePreparedAsync(output)); Assert.Equal(new byte[] { 42 }, output.ToArray()); Assert.True(output.CanWrite);
        content.Modules = [true]; content.Kind = BarcodeKind.QrCode; content.MatrixSize = 2;
        await Assert.ThrowsAsync<InvalidDataException>(() => report.SavePreparedAsync(output)); Assert.Equal(new byte[] { 42 }, output.ToArray());
        content.Modules = [true, false, false, true];
        using CancellationTokenSource cancel = new(); cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.SavePreparedAsync(output, cancel.Token)); Assert.Equal(new byte[] { 42 }, output.ToArray());
    }

    /// <summary>模块是冻结结果，不据最终文字再编码；故意与文字不同也必须无损保留。</summary>
    [Fact]
    public async Task FrozenQrGridIsNotReencodedFromText()
    {
        using var input = Input("<preparedreport><pages><ReportPage><DataBand><BarcodeObject Barcode='QR Code' Text='不可重编码' Width='75.6' Height='75.6' ArtsReport.BarcodeModules='1001' ArtsReport.BarcodeMatrixSize='2'/></DataBand></ReportPage></pages></preparedreport>");
        using Report report = new(); await report.LoadPreparedAsync(input);
        byte[] png = (await report.RenderPreparedAsync(RenderFormat.Png)).Content;
        using MemoryStream output = new(); await report.SavePreparedAsync(output); output.Position = 0;
        using Report loaded = new(); await loaded.LoadPreparedAsync(output);
        var barcode = Assert.IsType<BarcodeLayoutContent>(loaded.PreparedPages!.Pages[0].Bands[0].Components[0].Content);
        Assert.Equal(new[] { true, false, false, true }, barcode.Modules); Assert.Equal(2, barcode.MatrixSize);
        Assert.Equal(png, (await loaded.RenderPreparedAsync(RenderFormat.Png)).Content);
    }

    private static MemoryStream Input(string xml) => new(Encoding.UTF8.GetBytes(xml));

    /// <summary>真实文件入口使用同一管线，失败或预取消不能替换已保存的准备文件。</summary>
    [Fact]
    public async Task FileRoundTripKeepsOldBytesOnFailure()
    {
        string path = Path.Combine(Path.GetTempPath(), "artsreport-barcode-" + Guid.NewGuid().ToString("N") + ".fpx");
        try
        {
            using var input = Input("<preparedreport><pages><ReportPage><DataBand><BarcodeObject Barcode='QR Code' Text='frozen' ArtsReport.BarcodeModules='1001' ArtsReport.BarcodeMatrixSize='2'/></DataBand></ReportPage></pages></preparedreport>");
            using Report report = new(); await report.LoadPreparedAsync(input); await report.SavePreparedAsync(path);
            byte[] expected = await File.ReadAllBytesAsync(path);
            var content = Assert.IsType<BarcodeLayoutContent>(report.PreparedPages!.Pages[0].Bands[0].Components[0].Content);
            content.MatrixSize = int.MaxValue;
            await Assert.ThrowsAsync<InvalidDataException>(() => report.SavePreparedAsync(path)); Assert.Equal(expected, await File.ReadAllBytesAsync(path));
            content.MatrixSize = 2;
            using CancellationTokenSource cancel = new(); cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.SavePreparedAsync(path, cancel.Token)); Assert.Equal(expected, await File.ReadAllBytesAsync(path));
            using Report loaded = new(); await loaded.LoadPreparedAsync(path);
            Assert.Equal(new[] { true, false, false, true }, ((BarcodeLayoutContent)loaded.PreparedPages!.Pages[0].Bands[0].Components[0].Content!).Modules);
        }
        finally { File.Delete(path); }
    }

    /// <summary>模块扩展仍受宿主整包展开预算，不把固定单组件上限当作绕过总限额的旁路。</summary>
    [Fact]
    public async Task ExpandedCharacterBudgetStillApplies()
    {
        using var input = Input($"<preparedreport><pages><ReportPage><DataBand><BarcodeObject Barcode='Code128' Text='frozen' ArtsReport.BarcodeModules='{new string('1', 1000)}'/></DataBand></ReportPage></pages></preparedreport>");
        await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedLayoutReader().ReadAsync(input, new() { MaximumExpandedCharacters = 256 }));
    }
}
