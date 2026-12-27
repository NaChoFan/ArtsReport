using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Integration;
using ArtsReport.Rendering;
using SkiaSharp;

namespace ArtsReport.Tests.Compatibility.Fpx;

/// <summary>准备文件中的确定形状/直线/复选框；协议夹具自行编写，不冒充商业程序集输出。</summary>
public sealed class FpxPrimitiveTests
{
    /// <summary>原生固定外观转换为同一内容模型，位置只叠加一次，笔画像素转换为磅。</summary>
    [Theory]
    [InlineData("ShapeObject", "Shape='RoundRectangle' Fill='Red' Border.Width='2'", typeof(ShapeLayoutContent))]
    [InlineData("LineObject", "Diagonal='true' Reverse='true' Border.Width='2'", typeof(LineLayoutContent))]
    [InlineData("CheckBoxObject", "Checked='false' Expression='throw' HideIfUnchecked='true' UncheckedSymbol='Minus'", typeof(CheckBoxLayoutContent))]
    public async Task NativePrimitivesRestoreWithoutEvaluation(string type, string attributes, Type expected)
    {
        using MemoryStream input = Input($"<preparedreport><pages><ReportPage><DataBand Top='37.8'><{type} Name='P' Left='7.56' Top='3.78' Width='75.6' Height='37.8' {attributes}/></DataBand></ReportPage></pages></preparedreport>");
        var restored = await new FpxPreparedLayoutReader().ReadAsync(input); var component = restored.Layout.Pages[0].Bands[0].Components[0];
        Assert.Equal(expected, component.Content!.GetType()); Assert.Equal(12, component.Bounds.Left, 8); Assert.Equal(21, component.Bounds.Top, 8); Assert.True(component.IsVisible);
        if (component.Content is ShapeLayoutContent shape) { Assert.Equal(ShapeKind.RoundedRectangle, shape.Kind); Assert.Equal(1.5, shape.StrokeWidth); Assert.Equal("#ff0000", shape.FillColor); }
        if (component.Content is LineLayoutContent line) { Assert.True(line.Diagonal); Assert.True(line.Reverse); Assert.Equal(1.5, line.StrokeWidth); }
        if (component.Content is CheckBoxLayoutContent check) { Assert.False(check.IsChecked); Assert.Equal(CheckBoxUncheckedSymbol.Minus, check.UncheckedSymbol); Assert.Equal("", check.Text); }
    }

    /// <summary>正常准备与准备文件恢复使用同一绘图参数转换；七格式可消费重开后结果。</summary>
    [Fact]
    public async Task PreparedGraphicalComponentsSaveAndReopen()
    {
        using Report report = await Report.FromStringAsync("{\"name\":\"图形准备页\",\"pages\":[{\"name\":\"P\"}]}");
        report.Document.Pages[0].Bands.Add(new() { Name = "B", Kind = ReportBandKind.ReportTitle, Height = 60, Components =
        [
            new ShapeObject { Name = "S", Width = 30, Height = 12, Kind = ShapeKind.Ellipse, FillColor = "#abcd12", StrokeColor = "#123456", StrokeWidth = 1.23456789 },
            new LineObject { Name = "L", Top = 15, Width = 40, Height = 10, Reverse = true, Diagonal = true, Color = "#654321", StrokeWidth = 1.25,
                StartCap = new() { Style = LineCapStyle.Circle, Width = 3.5, Height = 4.25 }, EndCap = new() { Style = LineCapStyle.Arrow, Width = 5.5, Height = 6.25 }, DashPattern = [1, 2, 3] },
            new CheckBoxObject { Name = "C", Top = 35, Width = 40, Height = 10, Text = "已审核 [literal]", CheckedSymbol = CheckBoxCheckedSymbol.Cross, CheckColor = "#aa1234", CheckWidthRatio = 1.23456789 },
        ] });
        await report.PrepareAsync(); string expected = Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Html)).Content);
        using MemoryStream stream = new(); await report.SavePreparedAsync(stream); stream.Position = 0;
        using Report loaded = new(); await loaded.LoadPreparedAsync(stream);
        Assert.Equal(expected, Encoding.UTF8.GetString((await loaded.RenderPreparedAsync(RenderFormat.Html)).Content));
        var components = loaded.PreparedPages!.Pages[0].Bands[0].Components;
        Assert.Equal(1.23456789, Assert.IsType<ShapeLayoutContent>(components[0].Content).StrokeWidth);
        var line = Assert.IsType<LineLayoutContent>(components[1].Content); Assert.Equal(new double[] { 1, 2, 3, 1, 2, 3 }, line.DashPattern); Assert.Equal(6.25, line.EndCap.Height);
        var check = Assert.IsType<CheckBoxLayoutContent>(components[2].Content); Assert.Equal("已审核 [literal]", check.Text); Assert.Equal(1.23456789, check.CheckWidthRatio);
        foreach (RenderFormat format in new[] { RenderFormat.Pdf, RenderFormat.Png, RenderFormat.Svg, RenderFormat.Xlsx, RenderFormat.Docx, RenderFormat.Csv })
            Assert.NotEmpty((await loaded.RenderPreparedAsync(format)).Content);
    }

    private static MemoryStream Input(string xml) => new(Encoding.UTF8.GetBytes(xml));

    /// <summary>坏外观和未映射的原生能力必须保留对象与行号诊断，而不是默认值降级。</summary>
    [Theory]
    [InlineData("ShapeObject", "Shape='Unknown'")]
    [InlineData("ShapeObject", "Curve='5'")]
    [InlineData("ShapeObject", "Border.Style='Dash'")]
    [InlineData("ShapeObject", "Fill='[secret]'")]
    [InlineData("ShapeObject", "Border.Width='0'")]
    [InlineData("LineObject", "Border.Width='NaN'")]
    [InlineData("LineObject", "ArtsReport.StrokeWidth='0'")]
    [InlineData("LineObject", "StartCap.Style='999'")]
    [InlineData("LineObject", "EndCap.Width='101'")]
    [InlineData("LineObject", "Diagonal='perhaps'")]
    [InlineData("LineObject", "DashPattern='1,0,2'")]
    [InlineData("LineObject", "DashPattern='1,NaN,2'")]
    [InlineData("CheckBoxObject", "Editable='true'")]
    [InlineData("CheckBoxObject", "Checked='unknown'")]
    [InlineData("CheckBoxObject", "CheckedSymbol='999'")]
    [InlineData("CheckBoxObject", "CheckWidthRatio='2.1'")]
    [InlineData("CheckBoxObject", "CheckColor='Invisible'")]
    [InlineData("CheckBoxObject", "ArtsReport.BorderLines='256'")]
    [InlineData("CheckBoxObject", "ArtsReport.Background='bad'")]
    [InlineData("CheckBoxObject", "Width='-1'")]
    public async Task RejectsUnrestoredPrimitiveAppearance(string type, string attributes)
    {
        using var stream = Input($"<preparedreport>\n<pages><ReportPage><DataBand>\n<{type} Name='Bad' {attributes}/></DataBand></ReportPage></pages></preparedreport>");
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedLayoutReader().ReadAsync(stream));
        Assert.Equal("Bad", error.Data["FpxObjectName"]); Assert.True(Convert.ToInt32(error.Data["FpxLineNumber"]) >= 3);
    }

    /// <summary>旧V1与新V2都可读；新写出的扩展协议显式升级版本，不能冒充旧宿主支持。</summary>
    [Theory]
    [InlineData("1")]
    [InlineData("2")]
    public async Task ReadsKnownVersionsAndWritesVersionTwo(string version)
    {
        using var stream = Input($"<preparedreport ArtsReport.SnapshotVersion='{version}'><pages><ReportPage><DataBand><TextObject Text='旧正文'/></DataBand></ReportPage></pages></preparedreport>");
        using Report report = new(); await report.LoadPreparedAsync(stream);
        using MemoryStream output = new(); await report.SavePreparedAsync(output);
        Assert.Contains("ArtsReport.SnapshotVersion=\"2\"", Encoding.UTF8.GetString(output.ToArray()));
        output.Position = 0; using Report loaded = new(); await loaded.LoadPreparedAsync(output);
        Assert.Equal("旧正文", Assert.IsType<TextLayoutContent>(loaded.PreparedPages!.Pages[0].Bands[0].Components[0].Content).Text);
    }

    /// <summary>别名属性差量恢复最终状态，不执行源表达式/HideIfUnchecked，也不复制未打印的原型孩子。</summary>
    [Fact]
    public async Task AliasDeltasPreserveFrozenVisibility()
    {
        using var stream = Input("""
            <preparedreport><pages><p><b><c Checked="false"/><c Visible="false"/><s Fill="Blue"/><l/></b></p></pages>
            <sourcepages><ReportPage Name="Page"><DataBand Name="Rows">
            <CheckBoxObject Name="Check" Checked="true" Expression="throw" HideIfUnchecked="true"/>
            <ShapeObject Name="Shape" Shape="Diamond" Fill="Red"/><LineObject Name="Line" Diagonal="true"/>
            </DataBand></ReportPage></sourcepages>
            <dictionary><p name="Page0"/><b name="Page0.Rows"/><c name="Page0.Check"/><s name="Page0.Shape"/><l name="Page0.Line"/></dictionary></preparedreport>
            """);
        var restored = await new FpxPreparedLayoutReader().ReadAsync(stream);
        var items = restored.Layout.Pages[0].Bands[0].Components;
        Assert.Equal(4, items.Count); Assert.True(items[0].IsVisible); Assert.False(items[1].IsVisible);
        Assert.False(Assert.IsType<CheckBoxLayoutContent>(items[0].Content).IsChecked);
        Assert.True(Assert.IsType<CheckBoxLayoutContent>(items[1].Content).IsChecked);
        var shape = Assert.IsType<ShapeLayoutContent>(items[2].Content); Assert.Equal(ShapeKind.Diamond, shape.Kind); Assert.Equal("#0000ff", shape.FillColor);
        Assert.Null(items[2].Background); Assert.True(Assert.IsType<LineLayoutContent>(items[3].Content).Diagonal);
    }

    /// <summary>31个原始虚线项展开后为62项，多次准备文件往返保持同一周期且不共享可变线帽。</summary>
    [Fact]
    public async Task LongOddDashPatternIsIdempotentAcrossPreparedFiles()
    {
        double[] raw = Enumerable.Range(1, 31).Select(value => (double)value).ToArray();
        var normalized = LineDashPattern.Normalize(raw); Assert.Equal(62, normalized.Count);
        Assert.Equal(normalized, LineDashPattern.Normalize(normalized));
        using var stream = Input("<preparedreport><pages><ReportPage><DataBand><LineObject DashPattern='" + string.Join(",", raw) + "'/></DataBand></ReportPage></pages></preparedreport>");
        using Report report = new(); await report.LoadPreparedAsync(stream);
        for (int index = 0; index < 3; index++)
        {
            using MemoryStream saved = new(); await report.SavePreparedAsync(saved); saved.Position = 0; await report.LoadPreparedAsync(saved);
            Assert.Equal(normalized, Assert.IsType<LineLayoutContent>(report.PreparedPages!.Pages[0].Bands[0].Components[0].Content).DashPattern);
        }
        LineObject source = new() { StartCap = new() { Width = 3 } }; var content = ReportPrimitiveContentFactory.CreateLine(source);
        source.StartCap.Width = 10; Assert.Equal(3, content.StartCap.Width);
    }

    /// <summary>超过上限或非规范的长节奏不能被静默截断；复杂属性同样拒绝。</summary>
    [Fact]
    public async Task RejectsTruncatedDashesAndComplexProperties()
    {
        foreach (string component in new[]
        {
            "<LineObject DashPattern='" + string.Join(",", Enumerable.Range(1, 34)) + "'/>",
            "<LineObject DashPattern='" + string.Join(",", Enumerable.Repeat(1, 65)) + "'/>",
            "<ShapeObject><Fill/></ShapeObject>", "<CheckBoxObject><Highlight/></CheckBoxObject>",
        })
        {
            using var stream = Input("<preparedreport><pages><ReportPage><DataBand>" + component + "</DataBand></ReportPage></pages></preparedreport>");
            await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedLayoutReader().ReadAsync(stream));
        }
    }

    /// <summary>使用生产PNG导出实际检查椭圆内部与包围矩形角落，防止Fill被重复应用为矩形背景。</summary>
    [Fact]
    public async Task NativeEllipseFillDoesNotPaintBoundingRectangle()
    {
        using var input = Input("<preparedreport><pages><ReportPage PaperWidth='60' PaperHeight='60' LeftMargin='0' TopMargin='0' RightMargin='0' BottomMargin='0'><DataBand><ShapeObject Shape='Ellipse' Left='37.8' Top='37.8' Width='113.4' Height='113.4' Fill='Red'/></DataBand></ReportPage></pages></preparedreport>");
        using Report report = new(); await report.LoadPreparedAsync(input);
        byte[] png = (await report.RenderPreparedAsync(RenderFormat.Png)).Content;
        using SKBitmap bitmap = SKBitmap.Decode(png); Assert.NotNull(bitmap);
        SKColor At(double x, double y) => bitmap.GetPixel((int)Math.Round(x / 60 * bitmap.Width), (int)Math.Round(y / 60 * bitmap.Height));
        SKColor center = At(25, 25), corner = At(11, 11);
        Assert.True(center.Red > 240 && center.Green < 15 && center.Blue < 15);
        Assert.True(corner.Alpha == 0 || corner.Red > 240 && corner.Green > 240 && corner.Blue > 240);
        using MemoryStream saved = new(); await report.SavePreparedAsync(saved); saved.Position = 0;
        await report.LoadPreparedAsync(saved);
        using SKBitmap reopened = SKBitmap.Decode((await report.RenderPreparedAsync(RenderFormat.Png)).Content);
        Assert.Equal(bitmap.Bytes, reopened.Bytes);
    }
}
