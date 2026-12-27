using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer.Expressions;

/// <summary>原生矩阵角区只预检实际维度范围内的潜在源格，按恢复后的宿主上下文检查引用。</summary>
public sealed class DesignerMatrixCornerReferenceTests
{
    private static (DesignerState State, MatrixObject Matrix, TableCell Cell) Create()
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        state.Report.DataSources.Add(new() { Name = "Host", Kind = ReportDataSourceKind.Sql, Query = "不执行", Fields = [new() { Name = "HostOnly" }] });
        state.Report.DataSources.Add(new() { Name = "Own", Kind = ReportDataSourceKind.Sql, Query = "不执行",
            Fields = [new() { Name = "OwnOnly" }, new() { Name = "R" }, new() { Name = "S" }, new() { Name = "C" }, new() { Name = "V" }] });
        TableCell cell = new() { Expression = "[Fields.OwnOnly] + [Parameters.Missing]" };
        MatrixObject matrix = new() { Name = "CornerRefs", Width = 80, Height = 20, DataSourceName = "Own", UseNativeCorner = true,
            RowDimensions = [new() { Expression = "[Fields.R]" }, new() { Expression = "[Fields.S]" }], ColumnExpression = "[Fields.C]", ValueExpression = "[Fields.V]",
            Appearance = new() { Headers = [new() { RowHeaders = [new() { Text = "正常" }, cell] }] } };
        page.Bands.Add(new() { Name = "HostBand", Kind = ReportBandKind.Data, DataSourceName = "Host", Height = 30, Components = [matrix] });
        return (state, matrix, cell);
    }

    /// <summary>普通或合并覆盖源格均求值，引用按Host而非Own检查并保留物理角区列2；选择Matrix而非普通Cell。</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public void CornerUsesHostAndPreservesCoveredSourcePosition(bool covered)
    {
        var (state, matrix, _) = Create(); if (covered) matrix.Appearance!.Headers[0].RowHeaders[0].ColumnSpan = 2;
        state.ValidateReport();
        foreach (string code in new[] { "EXPRESSION_FIELD_NOT_FOUND", "EXPRESSION_PARAMETER_NOT_FOUND" })
        {
            var issue = Assert.Single(state.ValidationIssues, item => item.Code == code);
            Assert.EndsWith("Appearance/Headers/1/RowHeaders/2/Expression", issue.Path);
            state.SelectValidationIssue(issue); Assert.Same(matrix, state.SelectedComponent); Assert.Null(state.SelectedTableCell);
        }
        state.MarkChanged(); Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
    }

    /// <summary>关闭原生角区不会执行源格正文，因此不预检被忽略的坏引用。</summary>
    [Fact]
    public void DisabledNativeCornerDoesNotCheckSourceText()
    {
        var (state, matrix, _) = Create(); matrix.UseNativeCorner = false; state.ValidateReport();
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
    }

    /// <summary>超出有效行列维度范围的原型与普通正文角色文字都不参与角区求值，不误报。</summary>
    [Fact]
    public void OutOfRangeAndBodyPrototypeTextAreIgnored()
    {
        var (state, matrix, cell) = Create(); cell.Expression = null; cell.Text = "正常";
        matrix.RowDimensions.Insert(0, new());
        matrix.ColumnDimensions = [new(), new() { Expression = "[Fields.C]" }];
        matrix.Appearance!.Headers[0].RowHeaders.Add(new() { Expression = "[Parameters.OutOfRange]" });
        matrix.Appearance.Headers.Add(new() { RowHeaders = [new() { Expression = "[Parameters.OutOfRange]" }] });
        matrix.Appearance.Detail.Detail.Expression = "[Parameters.BodyIgnored]";
        state.ValidateReport(); Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
    }

    /// <summary>显式表达式优先于内嵌正文，禁止表达式则两者都不求值；不改变角区既有政策。</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public void ExplicitAndDisabledExpressionPoliciesMatchRuntime(bool disabled)
    {
        var (state, _, cell) = Create(); cell.AllowExpressions = !disabled;
        cell.Expression = disabled ? "[Parameters.Ignored]" : "[Fields.HostOnly]"; cell.Text = "[Parameters.Ignored]";
        state.ValidateReport(); Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
    }

    /// <summary>有效维度集合与兼容属性都为空时运行仅输出诊断，角区源格不伪装为实际求值。</summary>
    [Fact]
    public void MissingEffectiveDimensionsDoNotCheckCorners()
    {
        var (state, matrix, _) = Create(); matrix.RowDimensions = [new()]; matrix.RowExpression = null;
        state.ValidateReport(); Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
    }

    /// <summary>正式显式JSON预览证明角区已恢复Host行，内嵌片段使用HostOnly而不是Own表。</summary>
    [Fact]
    public async Task HostCornerPrecheckAndActualPreviewAgree()
    {
        var (state, _, cell) = Create(); cell.Expression = null; cell.Text = "角区：[Fields.HostOnly]";
        state.ValidateReport(); Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"dataSources":{"Host":[{"HostOnly":"HOST_ONLY"}],"Own":[{"R":"A","S":"B","C":"C","V":3,"OwnOnly":"WRONG"}]}}"""));
        Assert.Contains("角区：HOST_ONLY", await state.PreviewHtmlAsync()); Assert.Null(state.ErrorMessage);
    }

    /// <summary>源正文片段保留UTF-16物理位置，诊断不按角区显示文字或合并后的坐标定位。</summary>
    [Fact]
    public void CornerInlineReferenceKeepsSourceFragmentPosition()
    {
        var (state, matrix, cell) = Create(); cell.Expression = null; cell.Text = "前缀 [Parameters.Missing]";
        state.ValidateReport(); var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_PARAMETER_NOT_FOUND");
        Assert.EndsWith("Appearance/Headers/1/RowHeaders/2/Text/表达式1/字符4", issue.Path);
        state.SelectValidationIssue(issue); Assert.Same(matrix, state.SelectedComponent); Assert.Null(state.SelectedTableCell);
    }
}
