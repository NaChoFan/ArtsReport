using ArtsReport.Core;
using ArtsReport.Designer.Abstractions;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Designer;

/// <summary>数据带诊断复用实际受限语法与排序优先级，区分字段、已声明参数及未支持的脚本。</summary>
public sealed class DesignerBandExpressionTests
{
    private static (DesignerState State, ReportBand Band) Create()
    {
        DesignerState state = new();
        state.Report.DataSources.Clear();
        state.Report.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "不执行",
            Fields = [new() { Name = "Name" }, new() { Name = "Amount", DataType = "Decimal" }, new() { Name = "Active", DataType = "Boolean" }] });
        var band = state.Report.Pages[0].Bands.Single(item => item.Kind == ReportBandKind.Data);
        band.DataSourceName = "Rows"; band.Components.Clear(); state.SelectBand(band);
        return (state, band);
    }

    /// <summary>分析原布局支持的比较/布尔组合、裸字段与字面量，未知复杂内容保持未验证而不按C#扫描。</summary>
    [Theory]
    [InlineData("([Fields.Amount] >= 10 && Active) || Name == \"[Fields.NotReal]\"", "Amount|Active|Name")]
    [InlineData("Name == '合成'", "Name")]
    [InlineData("!([Fields.Active])", "Active")]
    [InlineData("false && Missing", "Missing")]
    [InlineData("[Fields.Name] == [Parameters.Limit]", "Name|Parameters.Limit")]
    [InlineData("Amount >= 12.5 && Amount != null", "Amount")]
    [InlineData("Upper([Fields.Name])", "Upper([Fields.Name])")]
    [InlineData("[Fields.Name] == \"[Fields.X] && bad\"", "Name")]
    public void ReferencesUseRuntimeGrammar(string expression, string expected) =>
        Assert.Equal(expected, string.Join('|', ReportBandExpressionReferences.GetFilterFieldPaths(expression)));

    /// <summary>缺字段能定位实际数据带而非旁边组件，问题含具体属性；定位不创建撤销事务。</summary>
    [Fact]
    public void MissingFilterFieldSelectsBandAndEditingInvalidatesTarget()
    {
        var (state, band) = Create();
        band.FilterExpression = "Missing >= 10";
        state.ValidateReport();
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_FIELD_NOT_FOUND");
        Assert.EndsWith("/FilterExpression", issue.Path);
        Assert.Equal(band.Id, issue.ObjectId);
        Assert.Equal(ReportValidationSeverity.Error, issue.Severity);
        state.SelectReport(); state.SelectValidationIssue(issue);
        Assert.Same(band, state.SelectedBand); Assert.Null(state.SelectedComponent); Assert.False(state.CanUndo);
        band.FilterExpression = "Amount >= 10"; state.MarkChanged();
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
        state.SelectReport(); state.SelectValidationIssue(issue); Assert.Null(state.SelectedBand);
    }

    /// <summary>生效多键覆盖旧单键，禁用/空项不被误查；问题保留集合物理下标，回退时再查旧单键。</summary>
    [Fact]
    public void SortDiagnosticsFollowEffectiveOrderAndPhysicalIndex()
    {
        var (state, band) = Create();
        band.SortExpression = "OldMissing"; band.SortDirection = ReportSortDirection.Ascending;
        band.Sorts.Add(new() { Expression = "DisabledMissing", Direction = ReportSortDirection.None });
        band.Sorts.Add(new() { Expression = "", Direction = ReportSortDirection.Ascending });
        band.Sorts.Add(new() { Expression = "[Fields.CurrentMissing]", Direction = ReportSortDirection.Descending });
        state.ValidateReport();
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_FIELD_NOT_FOUND");
        Assert.EndsWith("/Sorts/3/Expression", issue.Path);
        Assert.Contains("CurrentMissing", issue.Message);
        band.Sorts[2].Direction = ReportSortDirection.None;
        state.ValidateReport();
        issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_FIELD_NOT_FOUND");
        Assert.EndsWith("/SortExpression", issue.Path); Assert.Contains("OldMissing", issue.Message);
        band.SortDirection = ReportSortDirection.None;
        state.ValidateReport();
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
    }

    /// <summary>重复引用同一个排序对象时仍标明每次物理出现的位置，不全部定位首项。</summary>
    [Fact]
    public void DuplicateSortObjectKeepsPhysicalOccurrences()
    {
        ReportBand band = new();
        ReportSortDefinition sort = new() { Expression = "Name", Direction = ReportSortDirection.Ascending };
        band.Sorts.Add(sort); band.Sorts.Add(sort);
        Assert.Equal(new int?[] { 0, 1 }, ReportBandExpressionReferences.GetSortFieldPaths(band).Select(item => item.SortIndex));
    }

    /// <summary>复杂表达式和超限只提示未验证，参数样式按真实字段路径看待，不冒称已执行模板参数。</summary>
    [Fact]
    public void UnsupportedAndBoundedAnalysisAreAdvisory()
    {
        var (state, band) = Create();
        band.FilterExpression = "Upper([Fields.Name])";
        state.ValidateReport();
        Assert.Contains(state.ValidationIssues, item => item.Code == "EXPRESSION_BAND_SYNTAX_UNVERIFIED" && item.Severity == ReportValidationSeverity.Warning);
        band.FilterExpression = new string('!', 40) + "Active";
        state.ValidateReport();
        Assert.Contains(state.ValidationIssues, item => item.Code == "EXPRESSION_BAND_SYNTAX_UNVERIFIED");
        Assert.Throws<ArgumentException>(() => ReportBandExpressionReferences.GetFilterFieldPaths(new string('x', 2049)));
        band.FilterExpression = "Amount > [Parameters.Limit]";
        state.Report.Parameters.Add(new() { Name = "Limit", DataType = "Decimal", DefaultValue = "10" });
        state.ValidateReport();
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code == "EXPRESSION_PARAMETER_NOT_FOUND");
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code == "EXPRESSION_RELATED_FIELD_UNVERIFIED" && item.Message.Contains("Parameters.Limit"));
        state.Report.Parameters.Clear();
        state.ValidateReport();
        Assert.Contains(state.ValidationIssues, item => item.Code == "EXPRESSION_PARAMETER_NOT_FOUND");
    }

    /// <summary>引用通过后用正式受控JSON及HTML确认过滤/排序真实生效，不改模板SQL或把诊断当运行验证。</summary>
    [Fact]
    public async Task ValidFilterAndSortReachRealPreview()
    {
        var (state, band) = Create();
        band.FilterExpression = "Amount >= 10 && Active";
        band.SortExpression = "Name"; band.SortDirection = ReportSortDirection.Descending;
        band.Components.Add(new TextObject { Width = 60, Height = 8, Expression = "[Fields.Name]" });
        state.ValidateReport();
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"dataSources":{"Rows":[{"Name":"KEEP_A","Amount":20,"Active":true},{"Name":"DROP_LOW","Amount":1,"Active":true},{"Name":"KEEP_Z","Amount":30,"Active":true},{"Name":"DROP_INACTIVE","Amount":30,"Active":false}]}}"""));
        string html = await state.PreviewHtmlAsync();
        Assert.Null(state.ErrorMessage);
        Assert.DoesNotContain("DROP_LOW", html); Assert.DoesNotContain("DROP_INACTIVE", html);
        Assert.Contains("KEEP_A", html); Assert.Contains("KEEP_Z", html);
        Assert.True(html.IndexOf("KEEP_Z", StringComparison.Ordinal) < html.IndexOf("KEEP_A", StringComparison.Ordinal));
        Assert.Equal("不执行", state.Report.DataSources[0].Query);
    }

    /// <summary>明细筛选优先读取显式参数，不能被有同名物理列的不同订单覆盖。</summary>
    /// <returns>使用临时数据的预览回归。</returns>
    [Fact]
    public async Task DetailParameterSelectsRowsBeforeRowNumberArithmetic()
    {
        var (state, band) = Create();
        state.Report.Parameters.Add(new() { Name = "Key", DataType = "String", DefaultValue = "West" });
        band.FilterExpression = "[Rows.Name] == [Parameters.Key]";
        band.Components.Add(new TextObject { Width = 150, Height = 9, Text = "[Rows.Amount] / [Row#] / [AbsRow#]" });
        band.Components[0].ConditionalFormats.Add(new() { Condition = "[Row#] % 2 == 0", Background = "#E7F3F4" });
        Assert.True(await state.ApplyPreviewDataAsync("""
            {"version":1,"dataSources":{"Rows":[
              {"Name":"West","Amount":711,"Parameters.Key":"West"},
              {"Name":"East","Amount":712,"Parameters.Key":"West"},
              {"Name":"East","Amount":713,"Parameters.Key":"West"}]},"parameters":{"Key":"East"}}
            """));
        var html = await state.PreviewHtmlAsync();
        Assert.Null(state.ErrorMessage);
        Assert.DoesNotContain("711 /", html);
        Assert.Contains("712 / 1 / 1", html);
        Assert.Contains("713 / 2 / 2", html);
        Assert.Contains("#E7F3F4", html);
    }

    /// <summary>删除原带后同ID新对象不能复用旧目标，也不能因没有组件而遗漏带表达式。</summary>
    [Fact]
    public void RecreatedBandCannotBorrowOldIssueTarget()
    {
        var (state, band) = Create(); band.FilterExpression = "Missing"; state.ValidateReport();
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_FIELD_NOT_FOUND");
        var page = state.Report.Pages[0]; page.Bands.Remove(band);
        page.Bands.Add(new() { Id = band.Id, Kind = ReportBandKind.Data, Name = band.Name });
        state.SelectReport(); state.SelectValidationIssue(issue); Assert.Null(state.SelectedBand);
    }
}
