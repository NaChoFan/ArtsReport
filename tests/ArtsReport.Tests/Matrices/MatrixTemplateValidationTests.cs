using ArtsReport.Core;
using ArtsReport.Designer.Abstractions;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Matrices;

/// <summary>验证交叉表静态配置诊断与设计器对象定位，不依赖运行时数据或表达式求值。</summary>
public sealed class MatrixTemplateValidationTests
{
    /// <summary>浮点格式错误提前报告，可用格式与独立Excel格式不误报。</summary>
    [Theory]
    [InlineData("Q2", true)]
    [InlineData("D2", true)]
    [InlineData("N2", false)]
    [InlineData("0.0%", false)]
    [InlineData("'元 '0.00", false)]
    [InlineData(null, false)]
    [InlineData(" ", false)]
    public void ValidatesDoubleDisplayFormat(string? format, bool invalid)
    {
        MatrixObject matrix = CreateMatrix();
        matrix.ValueFormat = format;
        matrix.ExcelNumberFormat = "[Red][<0]0.00;[Blue]0.00";
        IReadOnlyList<ReportValidationIssue> issues = Validate(matrix);
        Assert.Equal(invalid, issues.Any(issue => issue.Code == "MATRIX_VALUE_FORMAT_INVALID"));
        Assert.All(issues, issue =>
        {
            Assert.Equal(matrix.Id, issue.ObjectId);
            Assert.Equal(ReportValidationSeverity.Error, issue.Severity);
            Assert.Contains("数值显示格式无效", issue.Message, StringComparison.Ordinal);
        });
        Assert.Equal(format, matrix.ValueFormat);
    }

    /// <summary>只包含空维度的集合应回退旧表达式，没有旧表达式才产生缺失警告。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EmptyDimensionsFollowLegacyFallback(bool legacyConfigured)
    {
        MatrixObject matrix = CreateMatrix();
        matrix.RowDimensions.Add(new() { Expression = " ", SortDirection = (ReportSortDirection)99 });
        matrix.ColumnDimensions.Add(new() { Expression = "\t", SortDirection = (ReportSortDirection)99 });
        if (!legacyConfigured) { matrix.RowExpression = null; matrix.ColumnExpression = null; }
        IReadOnlyList<ReportValidationIssue> issues = Validate(matrix);
        Assert.Equal(legacyConfigured ? 0 : 2, issues.Count);
        Assert.DoesNotContain(issues, issue => issue.Code == "MATRIX_SORT_INVALID");
        if (!legacyConfigured)
        {
            Assert.Contains(issues, issue => issue.Code == "MATRIX_ROW_EMPTY");
            Assert.Contains(issues, issue => issue.Code == "MATRIX_COLUMN_EMPTY");
            Assert.All(issues, issue => Assert.Equal(ReportValidationSeverity.Warning, issue.Severity));
        }
    }

    /// <summary>有效多级维度不要求旧表达式，Count聚合不要求数值表达式或模板内数据源声明。</summary>
    [Theory]
    [InlineData(MatrixAggregateKind.Count, false)]
    [InlineData(MatrixAggregateKind.Sum, true)]
    [InlineData(MatrixAggregateKind.Average, true)]
    public void AllowsHostDataAndCountWithoutValue(MatrixAggregateKind kind, bool warning)
    {
        MatrixObject matrix = CreateMatrix();
        matrix.AggregateKind = kind;
        matrix.ValueExpression = null;
        matrix.RowExpression = null;
        matrix.ColumnExpression = null;
        matrix.RowDimensions.Add(new() { Expression = "[Rows.Region]" });
        matrix.ColumnDimensions.Add(new() { Expression = "[Rows.Year]" });
        IReadOnlyList<ReportValidationIssue> issues = Validate(matrix);
        Assert.Equal(warning ? 1 : 0, issues.Count);
        if (warning) Assert.Equal("MATRIX_VALUE_EMPTY", Assert.Single(issues).Code);
    }

    /// <summary>非法聚合与实际维度排序枚举都有稳定对象标识和精确结构路径。</summary>
    [Fact]
    public void InvalidEnumsAreErrorsWithDimensionPaths()
    {
        MatrixObject matrix = CreateMatrix();
        matrix.AggregateKind = (MatrixAggregateKind)99;
        matrix.ValueExpression = null;
        matrix.RowDimensions.Add(new() { Expression = "[Rows.Region]", SortDirection = (ReportSortDirection)99 });
        matrix.ColumnDimensions.Add(new() { Expression = "[Rows.Year]", SortDirection = (ReportSortDirection)99 });
        IReadOnlyList<ReportValidationIssue> issues = Validate(matrix);
        Assert.Equal(3, issues.Count);
        Assert.Contains(issues, issue => issue.Code == "MATRIX_AGGREGATE_INVALID");
        Assert.Contains(issues, issue => issue.Code == "MATRIX_SORT_INVALID" && issue.Path.EndsWith("/行维度[0]", StringComparison.Ordinal));
        Assert.Contains(issues, issue => issue.Code == "MATRIX_SORT_INVALID" && issue.Path.EndsWith("/列维度[0]", StringComparison.Ordinal));
        Assert.All(issues, issue => { Assert.Equal(matrix.Id, issue.ObjectId); Assert.Equal(ReportValidationSeverity.Error, issue.Severity); });
    }

    /// <summary>嵌套交叉表格式诊断可选中原对象，不改模型、脏状态或撤销记录。</summary>
    [Fact]
    public void DesignerLocatesNestedMatrixWithoutEditing()
    {
        DesignerState state = new();
        ReportBand band = state.Report.Pages[0].Bands.Single(item => item.Kind == ReportBandKind.Data);
        MatrixObject matrix = CreateMatrix();
        matrix.ValueFormat = "Q2";
        ContainerObject container = new() { Name = "Container", Width = 80, Height = 30, Components = [matrix] };
        band.Components.Add(container);
        bool dirty = state.HasUnsavedChanges;
        bool undo = state.CanUndo;
        bool redo = state.CanRedo;
        state.ValidateReport();
        ReportValidationIssue issue = Assert.Single(state.ValidationIssues, item => item.Code == "MATRIX_VALUE_FORMAT_INVALID");
        Assert.Contains("/组件/Container/组件/Matrix1", issue.Path, StringComparison.Ordinal);
        Assert.True(state.HasValidationIssue(matrix));
        state.SelectReport();
        state.SelectValidationIssue(issue);
        Assert.Same(matrix, state.SelectedComponent);
        Assert.Same(band, state.SelectedBand);
        Assert.Contains(issue.Code, state.StatusMessage, StringComparison.Ordinal);
        Assert.Same(matrix, Assert.Single(container.Components));
        Assert.Equal("Q2", matrix.ValueFormat);
        Assert.Equal(dirty, state.HasUnsavedChanges);
        Assert.Equal(undo, state.CanUndo);
        Assert.Equal(redo, state.CanRedo);
    }

    /// <summary>外观每种行角色都有精确定位，尚未启用的角色也要检查，不修改模型。</summary>
    [Theory]
    [InlineData("表头[0]")]
    [InlineData("明细")]
    [InlineData("行小计[0]")]
    [InlineData("底部总计")]
    public void AppearanceRolesHaveStableDiagnostics(string role)
    {
        MatrixObject matrix = CreateMatrix();
        MatrixRowAppearance invalid = new() { Height = double.NaN,
            Detail = new() { FontSize = 0, BorderWidth = double.PositiveInfinity,
                HorizontalAlignment = (TextHorizontalAlignment)99, BorderLines = (ReportBorderLines)128 } };
        matrix.Appearance = new();
        switch (role)
        {
            case "表头[0]": matrix.Appearance.Headers.Add(invalid); break;
            case "明细": matrix.Appearance.Detail = invalid; break;
            case "行小计[0]": matrix.Appearance.Subtotals.Add(invalid); break;
            case "底部总计": matrix.Appearance.Total = invalid; break;
        }
        var issues = Validate(matrix);
        Assert.Equal(5, issues.Count);
        Assert.Contains(issues, issue => issue.Code == "MATRIX_ROW_HEIGHT_INVALID" && issue.Path.EndsWith($"/外观/{role}"));
        Assert.Contains(issues, issue => issue.Code == "MATRIX_APPEARANCE_FONT_SIZE_INVALID");
        Assert.Contains(issues, issue => issue.Code == "MATRIX_APPEARANCE_BORDER_WIDTH_INVALID");
        Assert.Contains(issues, issue => issue.Code == "MATRIX_APPEARANCE_ALIGNMENT_INVALID");
        Assert.Contains(issues, issue => issue.Code == "MATRIX_APPEARANCE_BORDER_LINES_INVALID");
        Assert.All(issues, issue => { Assert.Equal(matrix.Id, issue.ObjectId); Assert.Contains($"/外观/{role}", issue.Path); Assert.Equal(ReportValidationSeverity.Error, issue.Severity); });
        Assert.True(double.IsNaN(invalid.Height));
    }

    /// <summary>稀疏角色可以继承，零行高/边宽合法，样式不消费的模板内容和跨度不误报。</summary>
    [Fact]
    public void SparseAppearanceAndInheritedStylesAreValid()
    {
        MatrixObject matrix = CreateMatrix();
        matrix.Appearance = new() { Detail = new() { Height = 0, RowHeaders = [new() { FontSize = 12 }],
            Detail = new() { BorderWidth = 0, Expression = "ignored", ColumnSpan = -1, RowSpan = -1,
                BorderLines = ReportBorderLines.Left | ReportBorderLines.Bottom }, Subtotals = [new() { FontSize = null }] } };
        Assert.Empty(Validate(matrix));
    }

    /// <summary>创建绑定宿主数据的有效最小交叉表。</summary>
    private static MatrixObject CreateMatrix() => new()
    {
        Name = "Matrix1", Width = 60, Height = 20, DataSourceName = "Rows",
        RowExpression = "[Rows.Region]", ColumnExpression = "[Rows.Year]", ValueExpression = "[Rows.Amount]",
    };

    /// <summary>在足够大的无数据绑定Band中执行生产模板校验器。</summary>
    private static IReadOnlyList<ReportValidationIssue> Validate(MatrixObject matrix) => new ReportTemplateValidator().Validate(new()
    {
        Pages = [new ReportPage { Name = "Page1", Bands = [new ReportBand { Name = "Data1", Height = 30, Components = [matrix] }] }],
    });
}
