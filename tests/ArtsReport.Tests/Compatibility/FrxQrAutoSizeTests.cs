using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Compatibility;

/// <summary>用合成数据验证 FRX 的二维码自动尺寸、静区和设计框兼容性。</summary>
public sealed class FrxQrAutoSizeTests
{
    /// <summary>按 300 DPI 核对有效码的尺寸及起点，再以较长内容重排，验证实际模块和源模板均未被填充或改写。</summary>
    /// <param name="settings">原始条码尺寸属性。</param>
    /// <param name="inset">四周静区的像素宽度。</param>
    /// <param name="module">一个模块的像素宽度。</param>
    [Theory]
    [InlineData("Zoom='0.55' Barcode.QuietZone='true'", 27.5, 6.875)]
    [InlineData("Zoom='0.55' AutoSize='true' Barcode.QuietZone='false'", 0, 6.875)]
    [InlineData("AutoSize='true'", 50, 12.5)]
    public async Task AutoSizeUsesResolvedMatrix(string settings, double inset, double module)
    {
        ReportDocument report = await LoadAsync(settings);
        BarcodeObject code = Assert.IsType<BarcodeObject>(report.Pages[0].Bands[0].Components[0]);
        var design = (code.Left, code.Top, code.Width, code.Height);
        ReportComponentLayoutFactory factory = new();
        foreach (string value in new[] { "ABC", new string('B', 80) })
        {
            LayoutComponent component = factory.Create(code, 30, new() { EvaluateExpression = (_, _) => value });
            BarcodeLayoutContent matrix = Assert.IsType<BarcodeLayoutContent>(component.Content);
            Assert.Null(matrix.DiagnosticMessage);
            Assert.Equal(value, matrix.Value);
            if (value == "ABC") Assert.Equal(21, matrix.MatrixSize);
            else Assert.True(matrix.MatrixSize > 21);
            Assert.Equal(matrix.MatrixSize * matrix.MatrixSize, matrix.Modules.Count);
            Assert.Equal(inset, LayoutUnitConverter.MillimetersToPixels(component.Bounds.Left - design.Left, 300), 6);
            Assert.Equal(inset, LayoutUnitConverter.MillimetersToPixels(component.Bounds.Top - design.Top - 30, 300), 6);
            Assert.Equal(module * matrix.MatrixSize, LayoutUnitConverter.MillimetersToPixels(component.Bounds.Width, 300), 6);
            Assert.Equal(component.Bounds.Width, component.Bounds.Height);
            Assert.Equal(design, (code.Left, code.Top, code.Width, code.Height));
        }
    }

    /// <summary>未指定自动尺寸、显式使用固定框及非 QR 码制均沿用原设计矩形。</summary>
    /// <param name="kind">FRX 中的条码类型。</param>
    /// <param name="settings">条码尺寸属性。</param>
    [Theory]
    [InlineData("QR Code", "")]
    [InlineData("QR Code", "AutoSize='false' Zoom='0.55'")]
    [InlineData("Code128", "Zoom='0.55' AutoSize='true'")]
    public async Task FixedSizeKeepsDesignRectangle(string kind, string settings)
    {
        ReportDocument report = await LoadAsync(settings, kind);
        BarcodeObject code = Assert.IsType<BarcodeObject>(report.Pages[0].Bands[0].Components[0]);
        Assert.Null(code.QrAutoZoom);
        LayoutComponent item = new ReportComponentLayoutFactory().Create(code, 30, new() { EvaluateExpression = (_, _) => "ABC" });
        Assert.Equal(new LayoutRectangle(code.Left, code.Top + 30, code.Width, code.Height), item.Bounds);
    }

    /// <summary>三种模板格式另存重开时保留缩放和关闭静区的设置。</summary>
    /// <param name="name">用于选择模板序列化器的文件名。</param>
    [Theory]
    [InlineData("sample.frx")]
    [InlineData("sample.artsreport.xml")]
    [InlineData("sample.artsreport.json")]
    public async Task ZoomAndQuietZoneRoundTrip(string name)
    {
        ReportDocument report = await LoadAsync("Zoom='0.55' Barcode.QuietZone='false'");
        ReportTemplateService templates = new([new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer(), new FrxReportTemplateSerializer()]);
        using MemoryStream stream = new();
        await templates.SaveAsync(stream, name, report);
        stream.Position = 0;
        ReportDocument reopened = await templates.LoadAsync(stream, name);
        BarcodeObject code = Assert.IsType<BarcodeObject>(reopened.Pages[0].Bands[0].Components[0]);
        Assert.Equal(0.55, code.QrAutoZoom);
        Assert.False(code.QrQuietZone);
    }

    /// <summary>无效自动缩放必须在导入时报出原始属性。</summary>
    /// <param name="zoom">无效的缩放属性文本。</param>
    [Theory]
    [InlineData("0")]
    [InlineData("NaN")]
    [InlineData("1e500")]
    public async Task InvalidZoomIdentifiesAttribute(string zoom)
    {
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => LoadAsync($"Zoom='{zoom}'"));
        Assert.Contains("FRX_QR_ZOOM_INVALID", error.ToString());
        Assert.Contains("@Zoom", error.ToString());
    }

    /// <summary>生成一个带表达式和非正方形设计框的条码，避免尺寸错误被正方形设计框掩盖。</summary>
    /// <param name="settings">供测试的尺寸属性。</param>
    /// <param name="kind">条码类型。</param>
    /// <returns>按原始 FRX 格式读取的合成报表。</returns>
    private static async Task<ReportDocument> LoadAsync(string settings, string kind = "QR Code")
    {
        string xml = $"""
            <Report><ReportPage Name="Page"><ReportTitleBand Name="Band" Height="150">
              <BarcodeObject Name="Code" Barcode="{kind}" ShowText="false" Expression="[Fields.Code]"
                Left="28.35" Top="15" Width="66.15" Height="30.05" {settings} />
            </ReportTitleBand></ReportPage></Report>
            """;
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml));
        ReportTemplateService templates = new([new FrxReportTemplateSerializer()]);
        return await templates.LoadAsync(input, "sample.frx");
    }
}
