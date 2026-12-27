using System.Xml.Linq;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Compatibility.FastReport;

namespace ArtsReport.Tests.Matrices;

/// <summary>原生自动策略/尺寸边界恢复与仍未完整覆盖的测量诊断，使用现有合成样例变体而非官方快照。</summary>
public sealed class MatrixNativeAutoSizeImportTests
{
    /// <summary>根自动开关、固定列/行和明确自动角色映射，原生毫米边界只换算一次，三模板保留。</summary>
    [Theory]
    [InlineData(TemplateFormat.Json)] [InlineData(TemplateFormat.Xml)] [InlineData(TemplateFormat.Frx)]
    public async Task NativeRolesAndLimitsSurviveThreeFormats(TemplateFormat format)
    {
        var xml = Source(); var native = xml.Descendants("MatrixObject").Single(); native.SetAttributeValue("AutoSize", true);
        foreach (var column in native.Elements("TableColumn")) column.SetAttributeValue("AutoSize", true);
        foreach (var row in native.Elements("TableRow")) row.SetAttributeValue("AutoSize", true);
        var firstColumn = native.Elements("TableColumn").First(); firstColumn.SetAttributeValue("AutoSize", false); firstColumn.SetAttributeValue("MinWidth", 18.9); firstColumn.SetAttributeValue("MaxWidth", 37.8);
        var firstRow = native.Elements("TableRow").First(); firstRow.SetAttributeValue("AutoSize", false); firstRow.SetAttributeValue("MinHeight", 26.46); firstRow.SetAttributeValue("MaxHeight", 37.8);
        ReportLoadOptions options = new(); var report = await Read(xml, options);
        Assert.Contains(options.Diagnostics, item => item.Code == "FRX_MATRIX_TEMPLATE_UNSUPPORTED");
        IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true }); var matrix = Matrix(report);
        Assert.True(matrix.AutoSize); Assert.False(matrix.ColumnSizes!.RowHeaders[0].AutoSize); Assert.True(matrix.ColumnSizes.Detail.AutoSize);
        Assert.Equal(5, matrix.ColumnSizes.RowHeaders[0].MinWidth, 6); Assert.Equal(10, matrix.ColumnSizes.RowHeaders[0].MaxWidth, 6);
        Assert.False(matrix.Appearance!.Headers[0].AutoSize); Assert.True(matrix.Appearance.Detail.AutoSize);
        Assert.Equal(7, matrix.Appearance.Headers[0].MinHeight, 6); Assert.Equal(10, matrix.Appearance.Headers[0].MaxHeight, 6);
        Assert.Equal(7, MatrixAppearanceResolver.CreateRow([], matrix.Appearance.Headers[0], 0).Height, 6);
    }

    /// <summary>原生Matrix省略AutoSize默认true，但模板行列省略AutoSize保存其原生默认false；默认最大行列值恢复。</summary>
    [Fact]
    public async Task MissingNativeRootAndRoleFlagsKeepDistinctDefaults()
    {
        var xml = Source(); xml.Descendants("MatrixObject").Single().Attribute("AutoSize")!.Remove();
        var report = await Read(xml, new()); var matrix = Matrix(report);
        Assert.True(matrix.AutoSize); Assert.False(matrix.ColumnSizes!.Detail.AutoSize); Assert.False(matrix.Appearance!.Detail.AutoSize);
        Assert.Equal(5000 / 3.78, matrix.ColumnSizes.Detail.MaxWidth, 6);
        Assert.Equal(1000 / 3.78, matrix.Appearance.Detail.MaxHeight, 6);
    }

    /// <summary>原生固定行高限制进入共享规则；单独自动行/列不因根关闭而被当成完整测量兼容。</summary>
    [Theory]
    [InlineData("fixed")] [InlineData("column")] [InlineData("row")]
    public async Task StrictModeDoesNotLoseAutomaticRoleDiagnostics(string mode)
    {
        var xml = Source(); var matrix = xml.Descendants("MatrixObject").Single();
        if (mode == "column") matrix.Elements("TableColumn").First().SetAttributeValue("AutoSize", true);
        else if (mode == "row") matrix.Elements("TableRow").First().SetAttributeValue("AutoSize", true);
        else matrix.Elements("TableRow").First().SetAttributeValue("MinHeight", 26.46);
        if (mode != "fixed") await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => Read(xml, new() { RejectUnsupportedContent = true }));
        else
        {
            var report = await Read(xml, new() { RejectUnsupportedContent = true });
            Assert.Equal(7, Matrix(report).Appearance!.Headers[0].MinHeight, 6);
        }
    }

    /// <summary>原生零最大值与产品不限的语义不同，固定模式也不能静默认可。</summary>
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task NativeZeroMaximumDoesNotBecomeUnlimited(bool column)
    {
        var xml = Source(); var matrix = xml.Descendants("MatrixObject").Single();
        matrix.Elements(column ? "TableColumn" : "TableRow").First().SetAttributeValue(column ? "MaxWidth" : "MaxHeight", 0);
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => Read(xml, new() { RejectUnsupportedContent = true }));
    }

    private static XDocument Source() => XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-matrix-corner.frx"));
    private static MatrixObject Matrix(ReportDocument report) => Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
    private static async Task<ReportDocument> Read(XDocument xml, ReportLoadOptions options)
    {
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml.ToString()));
        return await new FrxReportTemplateSerializer().ReadAsync(input, options);
    }
}
