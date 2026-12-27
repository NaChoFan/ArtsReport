using System.Text.Json;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Integration;

/// <summary>常用组件已有观察链接入真实Prepare，位置只来自实际失败来源，不猜动态数据点或角色格。</summary>
public sealed class PreparationComponentDiagnosticTests
{
    private const string Bad = "1 + * 2";

    /// <summary>组件条件原求值错误/非bool布局错误分别保持类型，空规则保留物理下标。</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task ComponentConditionKeepsActualRule(bool typeFailure)
    {
        using Report report = await CreateAsync(new TextObject { Name = "Conditional", Text = "正常", Width = 60, Height = 8,
            ConditionalFormats = [new(), new() { Condition = typeFailure ? "1" : Bad }] });
        if (typeFailure) await Assert.ThrowsAsync<ReportLayoutException>(() => report.PrepareAsync());
        else await Assert.ThrowsAsync<ReportExpressionException>(() => report.PrepareAsync());
        var diagnostic = Assert.IsType<ReportPreparationDiagnostic>(report.LastPreparationDiagnostic);
        Assert.Equal("ConditionalFormats/1/Condition", diagnostic.Property); Assert.Null(diagnostic.FragmentOrdinal);
    }

    /// <summary>图表沿原布局定位标记，系列保留原一基物理位置，不压缩空系列。</summary>
    [Theory]
    [InlineData("CategoryExpression")][InlineData("ValueExpression")]
    [InlineData("系列/2/ValueExpression")][InlineData("系列/2/CategoryExpression")]
    public async Task ChartKeepsObservedLocator(string property)
    {
        ChartObject chart = new() { Name = "Chart", Width = 80, Height = 20, DataSourceName = "Rows", CategoryExpression = "[Fields.C]", ValueExpression = "[Fields.V]" };
        if (property == "CategoryExpression") chart.CategoryExpression = Bad;
        else if (property == "ValueExpression") chart.ValueExpression = Bad;
        else
        {
            chart.Series = [new(), new() { ValueExpression = property.EndsWith("ValueExpression", StringComparison.Ordinal) ? Bad : "[Fields.V]" }];
            if (property.EndsWith("CategoryExpression", StringComparison.Ordinal)) chart.CategoryExpression = Bad;
        }
        using Report report = await CreateAsync(chart); await Assert.ThrowsAsync<ReportExpressionException>(() => report.PrepareAsync());
        var diagnostic = Assert.IsType<ReportPreparationDiagnostic>(report.LastPreparationDiagnostic);
        Assert.Equal("Chart", diagnostic.ComponentName); Assert.Equal(property, diagnostic.Property);
    }

    /// <summary>矩阵的过滤/维度/聚合输入分别来自实际观察，不能冒成普通Table格或压缩集合下标。</summary>
    [Theory]
    [InlineData("ValueExpression")][InlineData("FilterExpression")][InlineData("RowDimensions/2/Expression")]
    public async Task MatrixKeepsObservedProperty(string property)
    {
        MatrixObject matrix = Matrix();
        if (property == "ValueExpression") matrix.ValueExpression = Bad;
        else if (property == "FilterExpression") matrix.FilterExpression = Bad;
        else matrix.RowDimensions = [new(), new() { Expression = Bad }];
        using Report report = await CreateAsync(matrix); await Assert.ThrowsAsync<ReportExpressionException>(() => report.PrepareAsync());
        var diagnostic = Assert.IsType<ReportPreparationDiagnostic>(report.LastPreparationDiagnostic);
        Assert.Equal(nameof(MatrixObject), diagnostic.ComponentType); Assert.Equal(property, diagnostic.Property);
        Assert.Null(diagnostic.FragmentOrdinal);
    }

    /// <summary>矩阵角区源格的正文片段先于角色粗通知，不丢失源角色标记或第二片段的原始字符起点。</summary>
    [Fact]
    public async Task MatrixCornerKeepsSourceRoleAndFragment()
    {
        TableCell cell = new() { Text = "前[1+1]后[1 + * 2]" }; MatrixObject matrix = Matrix(); matrix.UseNativeCorner = true;
        matrix.RowDimensions = [new() { Expression = "[Fields.R]" }, new() { Expression = "[Fields.S]" }];
        matrix.Appearance = new() { Headers = [new() { RowHeaders = [new() { Text = "正常" }, cell] }] };
        using Report report = await CreateAsync(matrix); await Assert.ThrowsAsync<ReportExpressionException>(() => report.PrepareAsync());
        var diagnostic = Assert.IsType<ReportPreparationDiagnostic>(report.LastPreparationDiagnostic);
        Assert.Equal(nameof(MatrixObject), diagnostic.ComponentType); Assert.Equal("Appearance/Headers/1/RowHeaders/2/Text", diagnostic.Property);
        Assert.Equal(1, diagnostic.FragmentOrdinal); Assert.Equal(cell.Text.IndexOf("[1 + * 2]", StringComparison.Ordinal), diagnostic.Character);
    }

    /// <summary>矩阵聚合角色的非bool条件仍是原布局错误，标记保持角色和一基物理规则号。</summary>
    [Fact]
    public async Task MatrixRoleConditionIsNotOrdinaryTableCell()
    {
        MatrixObject matrix = Matrix(); matrix.Appearance = new() { Detail = new() { Detail = new() { ConditionalFormats = [new(), new() { Condition = "1" }] } } };
        using Report report = await CreateAsync(matrix); await Assert.ThrowsAsync<ReportLayoutException>(() => report.PrepareAsync());
        var diagnostic = Assert.IsType<ReportPreparationDiagnostic>(report.LastPreparationDiagnostic);
        Assert.Equal("Appearance/Detail/Detail/ConditionalFormats/2/Condition", diagnostic.Property); Assert.Null(diagnostic.Character);
    }

    /// <summary>HTML/RTF保留Content源UTF-16位置，不以解码/渲染后文字计算，不把正文存入快照。</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task RichContentKeepsRawSourcePosition(bool rtf)
    {
        string content = rtf ? "{\\rtf1\\ansi SYNTHETIC_PRIVATE🙂[1+1]后[1 + * 2]}" : "<b>SYNTHETIC_PRIVATE🙂[1+1]</b>后[1 + * 2]";
        using Report report = await CreateAsync(new RichTextObject { Name = "Rich", Content = content, IsHtml = !rtf, IsRtf = rtf, Width = 80, Height = 20 });
        await Assert.ThrowsAsync<ReportExpressionException>(() => report.PrepareAsync());
        var diagnostic = Assert.IsType<ReportPreparationDiagnostic>(report.LastPreparationDiagnostic);
        Assert.Equal("Content", diagnostic.Property); Assert.Equal(1, diagnostic.FragmentOrdinal); Assert.Equal(content.IndexOf("[1 + * 2]", StringComparison.Ordinal), diagnostic.Character);
        Assert.DoesNotContain("SYNTHETIC_PRIVATE", JsonSerializer.Serialize(diagnostic));
    }

    /// <summary>显式Expression覆盖坏正文时不发布Content伪定位，显式失败只能保持组件粗定位。</summary>
    [Fact]
    public async Task InactiveRichBodyDoesNotInventPosition()
    {
        RichTextObject rich = new() { Name = "Rich", Content = "<b>[1 + * 2]</b>", IsHtml = true, Expression = "3+4", Width = 80, Height = 20 };
        using Report report = await CreateAsync(rich); await report.PrepareAsync(); Assert.Null(report.LastPreparationDiagnostic);
        rich.Expression = Bad; await Assert.ThrowsAsync<ReportExpressionException>(() => report.PrepareAsync());
        var diagnostic = Assert.IsType<ReportPreparationDiagnostic>(report.LastPreparationDiagnostic);
        Assert.Null(diagnostic.Property); Assert.Null(diagnostic.FragmentOrdinal);
    }

    private static MatrixObject Matrix() => new() { Name = "Matrix", Width = 80, Height = 20, DataSourceName = "Rows",
        RowExpression = "[Fields.R]", ColumnExpression = "[Fields.C]", ValueExpression = "[Fields.V]" };

    private static async Task<Report> CreateAsync(ReportComponent component)
    {
        Report report = await Report.FromStringAsync("{\"pages\":[{\"bands\":[{\"kind\":\"ReportTitle\",\"height\":35}]}]}");
        report.Document.Pages[0].Bands[0].Components.Add(component);
        report.Document.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "不执行",
            Fields = [new() { Name = "R" }, new() { Name = "S" }, new() { Name = "C" }, new() { Name = "V", DataType = "Decimal" }] });
        report.RegisterJsonData("Rows", """[{"R":"A","S":"B","C":"C","V":3}]"""); return report;
    }
}
