using System.Reflection;
using ArtsReport.Core;
using ArtsReport.Designer.Abstractions;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using Microsoft.AspNetCore.Components;

namespace ArtsReport.Tests.Matrices;

/// <summary>矩阵正文成员的引用预检与样例/问题导航共用，不执行条件来推断引用。</summary>
public sealed class MatrixMemberReferenceTests
{
    private const string OwnerCode = "MATRIX_CONDITION_OWNER_MISMATCH";
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static ReportDocument Report() => new() { Parameters = [new() { Name = "Group", Parameters = [new() { Name = "RowIndex", DefaultValue = "1" }] }] };

    /// <summary>已知成员属于其他矩阵、当前矩阵未知成员均明确报错；大小写规则保持。</summary>
    [Theory]
    [InlineData("Other.RowIndex > 0", OwnerCode)]
    [InlineData("[Other.AggregateValue] > 0", OwnerCode)]
    [InlineData("Other.ColumnIndex == 0", OwnerCode)]
    [InlineData("Matrix1.Unknown > 0", "MATRIX_CONDITION_MEMBER_UNSUPPORTED")]
    public void WrongOwnerOrUnknownMemberIsError(string expression, string code)
    {
        var issue = Assert.Single(DesignerExpressionReferences.CheckMatrixCondition(Report(), "Matrix1", expression));
        Assert.Equal(code, issue.Code); Assert.True(issue.IsError);
    }

    /// <summary>字面量/注释/多级参数或对象不被拆成另一矩阵，合法当前成员不误报。</summary>
    [Theory]
    [InlineData("matrix1.rowindex == 0 && MATRIX1.ColumnIndex > 0")]
    [InlineData("\"Other.RowIndex\" == \"Matrix1.Unknown\"")]
    [InlineData("true /* Other.RowIndex > 1 */")]
    [InlineData("[Parameters.Group.RowIndex] == 1")]
    [InlineData("Some.Object.RowIndex > 1")]
    public void ProtectedTextAndUnclaimedSyntaxDoNotInventMemberErrors(string expression)
    {
        Assert.Empty(DesignerExpressionReferences.CheckMatrixCondition(Report(), "Matrix1", expression));
    }

    /// <summary>同一引用去重，但不同成员各有问题；字段与参数仍复用原诊断。</summary>
    [Fact]
    public void DeduplicationDoesNotHideOtherReferences()
    {
        var issues = DesignerExpressionReferences.CheckMatrixCondition(Report(), "Matrix1",
            "Other.RowIndex > 0 || other.RowIndex > 1 || Other.ColumnIndex > 1 || [Fields.V] > [Parameters.Missing]");
        Assert.Equal(2, issues.Count(item => item.Code == OwnerCode));
        Assert.Contains(issues, item => item.Code == "FIELD_SOURCE_UNAVAILABLE"); Assert.Contains(issues, item => item.Code == "PARAMETER_NOT_FOUND");
    }

    /// <summary>预检范围之外只有待验证提示，不把不认识的全部C#成员都当确定错误。</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public void OutOfSubsetIsAdvisory(bool longExpression)
    {
        var issue = Assert.Single(DesignerExpressionReferences.CheckMatrixCondition(Report(), longExpression ? "Matrix1" : "矩阵1", longExpression ? new string(' ', 2049) : "true"));
        Assert.Equal("MATRIX_CONDITION_REFERENCE_UNVERIFIED", issue.Code); Assert.False(issue.IsError);
    }

    /// <summary>目录中的三个成员同时被引用预检和安全样例认可，名称目录收敛后不出现候选可插但不能试算的漂移。</summary>
    [Theory]
    [InlineData("RowIndex")][InlineData("ColumnIndex")][InlineData("AggregateValue")]
    public async Task CatalogReferencesAndSampleAgree(string member)
    {
        var report = Report(); string expression = $"Matrix1.{member} >= 0";
        Assert.Contains(DesignerExpressionCatalog.BuildMatrixCondition(report, "Matrix1"), item => item.Snippet == $"Matrix1.{member}");
        Assert.Empty(DesignerExpressionReferences.CheckMatrixCondition(report, "Matrix1", expression));
        var result = await DesignerExpressionSample.EvaluateMatrixConditionAsync(report, "Matrix1", expression,
            """{"AggregateValue":3,"RowIndex":0,"ColumnIndex":0}""");
        Assert.True(result.Succeeded, result.Error);
    }

    /// <summary>专用fx直接读取同一新引用列表，不需要先执行试算。</summary>
    [Fact]
    public void FxUsesSameReferenceDiagnostics()
    {
        DesignerState state = new(); ExpressionEditor editor = new(); var matrix = new MatrixObject { Name = "Matrix1" }; var row = new MatrixRowAppearance();
        typeof(ExpressionEditor).GetProperty("State", Flags)!.SetValue(editor, state);
        typeof(ExpressionEditor).GetProperty("Value")!.SetValue(editor, "Other.RowIndex > 0");
        typeof(ExpressionEditor).GetProperty("MatrixConditionContext")!.SetValue(editor, new DesignerMatrixConditionContext(matrix, row.Detail, row, "Appearance/Detail/Detail"));
        typeof(ExpressionEditor).GetMethod("Open", Flags)!.Invoke(editor, null);
        var issues = Assert.IsAssignableFrom<IReadOnlyList<DesignerExpressionReferenceIssue>>(typeof(ExpressionEditor).GetProperty("ReferenceIssues", Flags)!.GetValue(editor));
        Assert.Equal(OwnerCode, Assert.Single(issues).Code);
    }

    /// <summary>问题保留源角色/物理规则号，选择真实矩阵；原角色父事务修正并显式重供数据后完整预览。</summary>
    [Fact]
    public async Task ValidationNavigationAndCorrectionCompleteLoop()
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        state.Report.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "不得执行" });
        MatrixObject matrix = new() { Name = "Matrix1", DataSourceName = "Rows", Width = 80, Height = 20,
            RowExpression = "[Fields.R]", ColumnExpression = "[Fields.C]", ValueExpression = "[Fields.V]", Appearance = new() };
        var row = matrix.Appearance.Detail; row.Detail.ConditionalFormats = [new(), new() { Condition = "Other.RowIndex > 1" }];
        page.Bands.Add(new() { Kind = ReportBandKind.Data, Height = 30, Components = [matrix] });
        string before = await state.CaptureSavePointAsync(); state.ValidateReport();
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_" + OwnerCode);
        Assert.Equal(ReportValidationSeverity.Error, issue.Severity); Assert.EndsWith("Appearance/Detail/Detail/ConditionalFormats/2/Condition", issue.Path);
        state.SelectValidationIssue(issue); Assert.Same(matrix, state.SelectedComponent); Assert.Null(state.SelectedTableCell);
        Assert.Equal(before, await state.CaptureSavePointAsync());
        MatrixCellAppearanceEditor parent = new();
        foreach (var entry in new Dictionary<string, object?> { ["State"] = state, ["Cell"] = row.Detail, ["MatrixOwner"] = matrix,
            ["RoleRow"] = row, ["RoleProperty"] = "Appearance/Detail/Detail", ["ConditionsEnabled"] = true })
            typeof(MatrixCellAppearanceEditor).GetProperty(entry.Key, Flags)!.SetValue(parent, entry.Value);
        PropertyInspector panel = new(); typeof(PropertyInspector).GetProperty("State", Flags)!.SetValue(panel, state);
        typeof(MatrixCellAppearanceEditor).GetProperty("CellChanged")!.SetValue(parent, EventCallback.Factory.Create<TableCell>(new object(), cell =>
            typeof(PropertyInspector).GetMethod("UpdateValue", Flags)!.Invoke(panel, [(Action)(() => row.Detail = cell)])));
        var context = new DesignerMatrixConditionContext(matrix, row.Detail, row, "Appearance/Detail/Detail");
        await (Task)typeof(MatrixCellAppearanceEditor).GetMethod("CommitGuardedConditionsAsync", Flags)!.Invoke(parent,
            [(state.Report, row.Detail, (DesignerMatrixConditionContext?)context), new List<ReportConditionalFormat> { new(), new() { Condition = "Matrix1.AggregateValue > 1", Background = "#abcdef" } }])!;
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code == "EXPRESSION_" + OwnerCode);
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"dataSources":{"Rows":[{"R":"A","C":"B","V":3}]}}"""));
        Assert.Contains("#abcdef", await state.PreviewHtmlAsync()); Assert.Null(state.ErrorMessage);
    }
}
