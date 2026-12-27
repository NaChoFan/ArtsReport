using System.Text;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Core;
using ArtsReport.Rendering;
using ArtsReport.Serialization;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Barcodes;

/// <summary>按公开原生协议自编的Code39准备夹具，不冒充商业程序集生成或全外观认证。</summary>
public sealed class NativePreparedCode39Tests
{
    /// <summary>无产品模块的原生参数按原生缺省恢复，原生停止符后没有额外空模块。</summary>
    [Theory]
    [InlineData("Text='AB'", 80, 64, 49)]
    [InlineData("Text=' AB '", 80, 64, 49)]
    [InlineData("Text='AB' Barcode.WideBarRatio='2.5'", 89.375, 71.5, 49)]
    [InlineData("Text='AB' Barcode.WideBarRatio='3' Barcode.CalcCheckSum='false'", 78.75, 63, 63)]
    [InlineData("Text=' AB ' Barcode.Trim='false'", 112.5, 90, 69)]
    [InlineData("Text=' ' Barcode.Trim='false'", 63.75, 51, 39)]
    [InlineData("", 177.5, 142, 109)]
    public async Task NativeDefaultsRestoreRealPattern(string attributes, double width, double total, int count)
    {
        using var input = Input(attributes, width);
        using Report report = new(); await report.LoadPreparedAsync(input);
        var component = report.PreparedPages!.Pages[0].Bands[0].Components[0]; var barcode = Assert.IsType<BarcodeLayoutContent>(component.Content);
        Assert.Equal(count, barcode.Modules.Count); Assert.Equal(total, BarcodeModuleMetrics.GetTotalWidth(barcode), 8);
        Assert.False(barcode.ShowText); Assert.True(barcode.Modules[^1]); Assert.Null(barcode.DiagnosticMessage);
    }

    private static MemoryStream Input(string attributes, double width, string showText = "false") => new(Encoding.UTF8.GetBytes($"<preparedreport>\n<pages><ReportPage><DataBand>\n<BarcodeObject Name='Native' ShowText='{showText}' Width='{width.ToString(System.Globalization.CultureInfo.InvariantCulture)}' Height='37.8' {attributes}/></DataBand></ReportPage></pages></preparedreport>"));

    /// <summary>独立已知*ABL*模式校验位序/宽度；实际PNG/PDF每段像素及新实例重开均一致，不用商业程序集生成假证据。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task KnownNativePatternReachesRasterAndFrozenRoundTrip(bool pdf)
    {
        using var input = Input("Text='AB' AutoSize='false' Barcode.Color='#123456' Expression='throw' DataColumn='NoQuery'", 256);
        using Report report = new(); await report.LoadPreparedAsync(input);
        var component = report.PreparedPages!.Pages[0].Bands[0].Components[0]; var barcode = (BarcodeLayoutContent)component.Content!;
        var patterns = new Dictionary<char, string> { ['*'] = "nwnnwnwnn", ['A'] = "wnnnnwnnw", ['B'] = "nnwnnwnnw", ['L'] = "nnwnnnnww" };
        List<bool> modules = []; List<double> widths = [];
        const string encoded = "*ABL*";
        for (int character = 0; character < encoded.Length; character++)
        {
            string pattern = patterns[encoded[character]];
            for (int index = 0; index < 9; index++) { modules.Add(index % 2 == 0); widths.Add(pattern[index] == 'w' ? 2 : 1); }
            if (character + 1 < encoded.Length) { modules.Add(false); widths.Add(1); }
        }
        Assert.Equal(modules, barcode.Modules); Assert.Equal(widths, barcode.ModuleWidths); Assert.Equal("AB", barcode.Value); Assert.Equal("#123456", component.Foreground);
        double units = pdf ? 72d / 25.4 : 96d / 25.4; component.Bounds = new(12 / units, 12 / units, 512 / units, 60 / units);
        using var bitmap = await BarcodeRasterTests.Raster(component, pdf, 540, 84, units); double left = 0;
        for (int index = 0; index < modules.Count; index++)
        {
            int x = 12 + (int)((left + widths[index] / 2) * 8); Assert.Equal(modules[index], bitmap.GetPixel(x, 42).Red < 128); left += widths[index];
        }
        var expected = new Dictionary<RenderFormat, byte[]>();
        foreach (var format in new[] { RenderFormat.Html, RenderFormat.Png, RenderFormat.Svg }) expected[format] = (await report.RenderPreparedAsync(format)).Content;
        using MemoryStream output = new(); await report.SavePreparedAsync(output); output.Position = 0;
        using Report loaded = new(); await loaded.LoadPreparedAsync(output);
        foreach (var pair in expected) Assert.Equal(pair.Value, (await loaded.RenderPreparedAsync(pair.Key)).Content);
        foreach (var format in new[] { RenderFormat.Pdf, RenderFormat.Xlsx, RenderFormat.Docx, RenderFormat.Csv }) Assert.NotEmpty((await loaded.RenderPreparedAsync(format)).Content);
    }

    /// <summary>非默认缩放/窄条宽度只有准备尺寸一致才接收，恢复不再次自动伸缩。</summary>
    [Fact]
    public async Task AutoSizeIsValidatedNotRecomputed()
    {
        using var input = Input("Text='AB' Zoom='2' Barcode.OneBarWidth='2'", 256);
        using Report report = new(); await report.LoadPreparedAsync(input); Assert.Equal(256 / 3.78, report.PreparedPages!.Pages[0].Bands[0].Components[0].Bounds.Width, 8);
        var cache = report.PreparedPages; using var contradictory = Input("Text='AB'", 79);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => report.LoadPreparedAsync(contradictory)); Assert.Contains("自动尺寸", error.Message); Assert.Same(cache, report.PreparedPages);
    }

    /// <summary>未支持的标签/旋转/外观/字符不能被默认值吞掉，也不执行源表达式。</summary>
    [Theory]
    [InlineData("Barcode='Code128' Text='AB'")] [InlineData("Barcode='Code39 Extended' Text='AB'")]
    [InlineData("Text='AB' Angle='90'")] [InlineData("Text='AB' Padding='1,0,0,0'")]
    [InlineData("Text='AB' Barcode.FitDevicePixels='true'")] [InlineData("Text='AB' AsBitmap='true'")]
    [InlineData("Text='AB' Barcode.WideBarRatio='1'")] [InlineData("Text='AB' Barcode.WideBarRatio='NaN'")]
    [InlineData("Text='AB' Barcode.CalcCheckSum='maybe'")] [InlineData("Text='AB' Barcode.Trim='maybe'")]
    [InlineData("Text='AB' AutoSize='maybe'")] [InlineData("Text='AB' Zoom='0'")]
    [InlineData("Text='AB' Barcode.OneBarWidth='0'")] [InlineData("Text='AB' Barcode.Color='Transparent'")]
    [InlineData("Text='AB' Border.Style='Dash'")] [InlineData("Text='abAB'")]
    [InlineData("Text='AB*CD'")] [InlineData("Text='AB中CD'")] [InlineData("Text=''")]
    [InlineData("Text='AB' ArtsReport.BarcodeModuleWidths='1,2,1'")]
    public async Task RejectsUnmappedNativeAppearance(string attributes)
    {
        using var input = Input(attributes, 80); using Report report = new();
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => report.LoadPreparedAsync(input)); Assert.Equal("Native", error.Data["FpxObjectName"]); Assert.True(Convert.ToInt32(error.Data["FpxLineNumber"]) >= 3);
    }

    /// <summary>原生标签默认true不冒充现有产品14磅说明区；坏布尔值同样拒绝。</summary>
    [Theory]
    [InlineData("true")] [InlineData("maybe")]
    public async Task LabelsAreNotApproximated(string showText)
    {
        using var input = Input("Text='AB'", 80, showText); using Report report = new(); await Assert.ThrowsAsync<InvalidDataException>(() => report.LoadPreparedAsync(input));
    }

    /// <summary>别名差量恢复最终状态/坐标，不重复HideIfNoData或复制未打印的源孩子。</summary>
    [Fact]
    public async Task AliasPreservesFinalNativeState()
    {
        using MemoryStream input = new(Encoding.UTF8.GetBytes("""
            <preparedreport><pages><p><b Top="7.56"><c Text="AB" Barcode.WideBarRatio="2.5" Width="89.375" Visible="false"/></b></p></pages>
            <sourcepages><ReportPage Name="P"><DataBand Name="B"><BarcodeObject Name="Code" Left="3.78" Top="3.78" Width="80" Height="37.8" ShowText="false" Text="AB" Expression="throw" HideIfNoData="true"/>
            <BarcodeObject Name="NotPrinted" Barcode="PDF417"/></DataBand></ReportPage></sourcepages>
            <dictionary><p name="Page0"/><b name="Page0.B"/><c name="Page0.Code"/></dictionary></preparedreport>
            """));
        using Report report = new(); await report.LoadPreparedAsync(input); var component = Assert.Single(report.PreparedPages!.Pages[0].Bands[0].Components);
        Assert.False(component.IsVisible); Assert.Equal(11, component.Bounds.Left, 8); Assert.Equal(13, component.Bounds.Top, 8);
        Assert.Equal(71.5, BarcodeModuleMetrics.GetTotalWidth((BarcodeLayoutContent)component.Content!), 8);
    }

    /// <summary>输入长度在编码器分配前有界，加载失败保留旧准备缓存。</summary>
    [Fact]
    public async Task InputLimitPrecedesPatternExpansion()
    {
        using var initial = Input("Text='AB'", 80); using Report report = new(); await report.LoadPreparedAsync(initial); var cache = report.PreparedPages;
        using var huge = Input($"Text='{new string('A', 63_000)}' AutoSize='false'", 80);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => report.LoadPreparedAsync(huge)); Assert.Contains("上限", error.Message); Assert.Same(cache, report.PreparedPages);
    }

    /// <summary>跨页共用原生展开预算；每个单对象都合法也不能绕过累计限制或替换旧缓存。</summary>
    [Fact]
    public async Task AggregateExpansionIsBoundedAcrossPages()
    {
        using var initial = Input("Text='AB'", 80); using Report report = new(); await report.LoadPreparedAsync(initial); var cache = report.PreparedPages;
        string text = new('A', 60_000);
        using MemoryStream input = new(Encoding.UTF8.GetBytes($"<preparedreport><pages><ReportPage><DataBand><BarcodeObject Name='First' Text='{text}' ShowText='false' AutoSize='false' Width='80' Height='37.8'/></DataBand></ReportPage><ReportPage><DataBand><BarcodeObject Name='Second' Text='{text}' ShowText='false' AutoSize='false' Width='80' Height='37.8'/></DataBand></ReportPage></pages></preparedreport>"));
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => report.LoadPreparedAsync(input)); Assert.Equal("Second", error.Data["FpxObjectName"]); Assert.Contains("累计", error.Message); Assert.Same(cache, report.PreparedPages);
        using var next = Input("Text='AB'", 80); await report.LoadPreparedAsync(next); Assert.Equal(49, ((BarcodeLayoutContent)report.PreparedPages!.Pages[0].Bands[0].Components[0].Content!).Modules.Count);
    }

    /// <summary>原生线性基类对RP加13位数据启用邮政附加布局，即使ShowText=false也不能当普通Code39接收。</summary>
    [Fact]
    public async Task PostalSpecialCaseIsNotRenderedAsPlainCode39()
    {
        using var input = Input("Text='RP1234567890123' AutoSize='false'", 80); using Report report = new();
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => report.LoadPreparedAsync(input)); Assert.Contains("俄邮", error.Message);
    }

    /// <summary>隐藏空原生对象只冻结不可见状态，不在重开时渲染NoDataText或改变Visible。</summary>
    [Fact]
    public async Task HiddenEmptyObjectStaysHidden()
    {
        using var input = Input("Text='' Visible='false' NoDataText='不可打印'", 80); using Report report = new(); await report.LoadPreparedAsync(input);
        var component = report.PreparedPages!.Pages[0].Bands[0].Components[0]; Assert.False(component.IsVisible); Assert.Empty(((BarcodeLayoutContent)component.Content!).Modules);
        using MemoryStream output = new(); await report.SavePreparedAsync(output); output.Position = 0; using Report loaded = new(); await loaded.LoadPreparedAsync(output);
        Assert.False(loaded.PreparedPages!.Pages[0].Bands[0].Components[0].IsVisible);
    }

    /// <summary>Trim=false沿正常模板/设计状态和准备快照保留，首尾空格不能被默认Trim吞掉。</summary>
    [Fact]
    public async Task TrimPreferenceRoundTripsAllTemplatesAndHistory()
    {
        using Report report = await Report.FromStringAsync("{\"pages\":[{}]}"); report.Document.Pages[0].Bands.Add(new() { Kind = ReportBandKind.ReportTitle, Height = 40,
            Components = [new BarcodeObject { Kind = BarcodeKind.Code39, Value = " AB ", Width = 60, Height = 20, Code39Trim = false }] });
        await report.PrepareAsync(); var expected = (BarcodeLayoutContent)report.PreparedPages!.Pages[0].Bands[0].Components[0].Content!; Assert.Equal(96, expected.Modules.Count);
        foreach (string format in new[] { "json", "xml", "frx" })
        {
            using Report loaded = await Report.FromStringAsync(await report.SaveToStringAsync("d." + format)); Assert.False(((BarcodeObject)loaded.Document.Pages[0].Bands[0].Components[0]).Code39Trim);
            await loaded.PrepareAsync(); Assert.Equal(expected.Modules, ((BarcodeLayoutContent)loaded.PreparedPages!.Pages[0].Bands[0].Components[0].Content!).Modules);
        }
        DesignerState state = new(); await state.OpenTemplateAsync(await report.SaveToStringAsync("d.json"), "d.json"); Assert.Null(state.ErrorMessage);
        state.CaptureEditSnapshot(); ((BarcodeObject)state.Report.Pages[0].Bands[0].Components[0]).Code39Trim = true; state.MarkChanged();
        await state.UndoAsync(); Assert.False(((BarcodeObject)state.Report.Pages[0].Bands[0].Components[0]).Code39Trim); await state.RedoAsync(); Assert.True(((BarcodeObject)state.Report.Pages[0].Bands[0].Components[0]).Code39Trim);
    }

    /// <summary>模板中的坏Trim/冲突声明必须明确拒绝，而非回退true；其他类型保留未启用偏好。</summary>
    [Theory]
    [InlineData("Barcode.Trim='perhaps'")] [InlineData("Barcode.Trim='true' ArtsReport.Code39Trim='false'")]
    public async Task TemplateTrimFlagsAreStrict(string attributes)
    {
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => Report.FromStringAsync($"<Report><ReportPage><ReportTitleBand><BarcodeObject Name='Trim' Barcode='Code39' Text='AB' {attributes}/></ReportTitleBand></ReportPage></Report>"));
        Assert.Contains("FRX_CODE39_TRIM_", error.Message); Assert.Contains("Trim", error.Message);
    }
}
