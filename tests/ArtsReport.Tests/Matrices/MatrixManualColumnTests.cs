using ArtsReport.Tests.Export.Word;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Scripting;
using ArtsReport.Export.Word;
using System.IO.Compression;
using System.Xml.Linq;
using System.Globalization;
using ArtsReport.Designer.Abstractions;

namespace ArtsReport.Tests.Matrices;

/// <summary>原生手工列模板的角色宽度、逐列上下限和动态重复，不按输出序号误套源列。</summary>
public sealed class MatrixManualColumnTests
{
    /// <summary>可识别自动角色恢复尺寸但仍诊断测量缺口；缺失明确列宽及未知原型数量不能猜测。</summary>
    [Theory]
    [InlineData("true", "Width='75.6'", "")]
    [InlineData("false", "Width='75.6' AutoSize='true'", "")]
    [InlineData("false", "", "")]
    [InlineData("false", "Width='75.6'", "<TableColumn Width='75.6'/>")]
    public async Task AmbiguousNativeColumnsStayDiagnosed(string autoSize, string detailAttributes, string extra)
    {
        string xml = $"<Report><ReportPage><ReportTitleBand><MatrixObject Name='Ambiguous' AutoSize='{autoSize}'>"
            + "<MatrixRows><Header Expression='R' Totals='false'/></MatrixRows><MatrixColumns><Header Expression='C' Totals='false'/></MatrixColumns><MatrixCells><Cell Expression='V'/></MatrixCells>"
            + $"<TableColumn Width='56.7'/><TableColumn {detailAttributes}/>{extra}</MatrixObject></ReportTitleBand></ReportPage></Report>";
        using MemoryStream input = new(System.Text.Encoding.UTF8.GetBytes(xml));
        ReportLoadOptions options = new();
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, options);
        var matrix = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
        if (detailAttributes.Length == 0 || extra.Length > 0) Assert.Null(matrix.ColumnSizes);
        else
        {
            Assert.NotNull(matrix.ColumnSizes); Assert.Equal(20, matrix.ColumnSizes.Detail.Width, 8);
            Assert.Equal(detailAttributes.Contains("AutoSize='true'", StringComparison.Ordinal), matrix.ColumnSizes.Detail.AutoSize);
        }
        Assert.Equal("FRX_MATRIX_TEMPLATE_UNSUPPORTED", Assert.Single(options.Diagnostics).Code);
        input.Position = 0;
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true }));
    }

    /// <summary>严格读取原生交叉格的手工宽度及上限、明细文件名、复合参数与悬停高光。事件还包含其他操作时必须继续拒绝。</summary>
    [Fact]
    public async Task OfficialInteractiveMatrixKeepsNativeColumnSizes()
    {
        await using FileStream input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "unsupported-official-interactive-matrix.frx"));
        ReportLoadOptions options = new() { RejectUnsupportedContent = true };
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, options);
        var matrix = Assert.Single(report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).OfType<MatrixObject>());
        var sizes = Assert.IsType<MatrixColumnSizeTemplate>(matrix.ColumnSizes);
        Assert.Equal(40, Assert.Single(sizes.RowHeaders).Width, 8);
        Assert.Equal(40, sizes.RowHeaders[0].MaxWidth, 8);
        Assert.Equal(32.5, sizes.Detail.Width, 8);
        Assert.Equal(50, sizes.Detail.MaxWidth, 8);
        Assert.Equal(32.5, sizes.Total!.Width, 8);
        Assert.Empty(options.Diagnostics);
        Assert.Equal(ReportHyperlinkKind.DetailReport, matrix.DetailCellLink!.Kind);
        Assert.Equal("Interactive Matrix - Details.frx", matrix.DetailCellLink.DetailTarget);
        Assert.Equal("Cell Address", matrix.DetailCellLink.DetailParameterName);
        Assert.True(MatrixGlassFill.TryRead(matrix.HoverBackground, out var color, out var blend));
        Assert.Equal("#ff8c00", color);
        Assert.Equal(.2, blend, 8);
        Assert.Equal("#4d4d4d", matrix.Appearance!.Detail.Detail.Background);

        input.Position = 0;
        var xml = XDocument.Load(input);
        var script = xml.Root!.Element("ScriptText")!;
        script.Value = script.Value.Replace("cell.Page.Refresh();", "cell.Page.Refresh(); Other.Action();", StringComparison.Ordinal);
        using var extra = new MemoryStream();
        xml.Save(extra);
        extra.Position = 0;
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() =>
            new FrxReportTemplateSerializer().ReadAsync(extra, new() { RejectUnsupportedContent = true }));
        Assert.Contains("FRX_MATRIX_TEMPLATE_UNSUPPORTED", error.Message);
    }

    /// <summary>两级列轴使明细和父级小计重复，三格式往返均保留独立宽度及毫米上下限。</summary>
    [Theory]
    [InlineData(TemplateFormat.Json)] [InlineData(TemplateFormat.Xml)] [InlineData(TemplateFormat.Frx)]
    public async Task NativeManualColumnsKeepRolesThroughRoundTrip(TemplateFormat format)
    {
        await using FileStream input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-matrix-manual-columns.frx"));
        ReportLoadOptions options = new() { RejectUnsupportedContent = true };
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, options);
        Assert.Empty(options.Diagnostics);
        IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        report = await serializer.ReadAsync(saved, options);
        var matrix = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
        var sizes = Assert.IsType<MatrixColumnSizeTemplate>(matrix.ColumnSizes);
        Assert.Equal(40, sizes.Detail.Width, 8); Assert.Equal(25, sizes.Detail.MinWidth, 8); Assert.Equal(30, sizes.Detail.MaxWidth, 8);
        ReportExecutionContext context = new();
        context.SetTable(new("Rows", Enumerable.Range(0, 4).Select(index => new ReportDataRow(new Dictionary<string, object?>
            { ["R"] = index / 2, ["C"] = index / 2, ["L"] = index % 2, ["V"] = 1 }))));
        BasicReportExpressionEvaluator evaluator = new();
        var result = await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        var component = Assert.Single(result.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components));
        var table = Assert.IsType<TableLayoutContent>(component.Content);
        double[] expected = [15, 20, 30, 30, 40, 30, 30, 40, 50];
        Assert.Equal(expected.Length, table.ColumnWidths.Count);
        for (int index = 0; index < expected.Length; index++) Assert.Equal(expected[index], table.ColumnWidths[index], 8);
        Assert.Equal(285, component.Bounds.Width, 8);
        Assert.Equal(60, matrix.Width, 8);
        var word = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = result });
        DocxExportTests.AssertValid(word.Content);
        using ZipArchive archive = new(new MemoryStream(word.Content), ZipArchiveMode.Read);
        using Stream document = archive.GetEntry("word/document.xml")!.Open();
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        double[] grid = XDocument.Load(document).Descendants(w + "gridCol").Select(column => double.Parse(column.Attribute(w + "w")!.Value, CultureInfo.InvariantCulture) * 25.4 / 1440).ToArray();
        Assert.Equal(expected.Length, grid.Length);
        for (int index = 0; index < expected.Length; index++) Assert.InRange(grid[index], expected[index] - .02, expected[index] + .02);
    }

    /// <summary>非法毫米参数或有效下限超过上限必须明确失败，不交换、不静默裁掉全局约束。</summary>
    [Theory]
    [InlineData(-1, 0, 0, 0)] [InlineData(double.NaN, 0, 0, 0)] [InlineData(double.PositiveInfinity, 0, 0, 0)]
    [InlineData(20, 30, 10, 0)] [InlineData(20, 0, 10, 15)]
    public void InvalidManualConstraintsFail(double width, double minimum, double maximum, double globalMinimum)
    {
        MatrixObject matrix = new() { Width = 60, DataColumnMinWidth = globalMinimum, ColumnSizes = new() {
            RowHeaders = [new() { Width = 15 }], Detail = new() { Width = width, MinWidth = minimum, MaxWidth = maximum } } };
        Assert.Throws<ReportLayoutException>(() => MatrixColumnWidthResolver.Apply(new(), matrix, 1, [-1]));
        var report = new ReportDocument { Pages = [new() { Bands = [new() { Components = [matrix] }] }] };
        Assert.Contains(new ReportTemplateValidator().Validate(report), issue => issue.Code == (width < 0 || !double.IsFinite(width) ? "MATRIX_COLUMN_SIZE_INVALID" : "MATRIX_COLUMN_SIZE_RANGE_INVALID"));
    }

    /// <summary>角色列定义与维度数量变化冲突时明确提示，不错位应用尺寸。</summary>
    [Fact]
    public void HeaderCountMismatchFails()
        => Assert.Throws<ReportLayoutException>(() => MatrixColumnWidthResolver.Apply(new(), new() { ColumnSizes = new() }, 1, [-1]));
}
