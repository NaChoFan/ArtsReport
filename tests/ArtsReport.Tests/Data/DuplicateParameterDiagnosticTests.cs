using System.Reflection;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Data;

/// <summary>重名参数不能使fx提示崩溃或被任意选中；仅诊断模板声明，不改变运行时兼容契约。</summary>
public sealed class DuplicateParameterDiagnosticTests
{
    /// <summary>完整参数路径按运行时大小写政策区分歧义，重复引用去重而不是重复定义去重。</summary>
    [Theory]
    [InlineData("Amount")][InlineData("amount")]
    public void RepeatedFullPathIsAnExplicitError(string secondName)
    {
        var report = Create(secondName);
        var issue = Assert.Single(DesignerExpressionReferences.Check(report, null, "[Parameters.Amount] + [Parameters.Amount]"));
        Assert.Equal("PARAMETER_SCHEMA_INVALID", issue.Code); Assert.True(issue.IsError);
        Assert.Contains("完整路径", issue.Message);
    }

    /// <summary>嵌套同一路径重复也明确报错，不仅检查根节点。</summary>
    [Fact]
    public void NestedDuplicateUsesFullPath()
    {
        ReportDocument report = new() { Parameters = [new() { Name = "Group", Parameters = [new() { Name = "Amount" }, new() { Name = "Amount" }] }] };
        var issue = Assert.Single(DesignerExpressionReferences.Check(report, null, "[Parameters.Group.Amount]"));
        Assert.Equal("PARAMETER_SCHEMA_INVALID", issue.Code); Assert.Equal("Parameters", issue.Reference);
    }

    /// <summary>不同父节点下的同名叶仍独立，不能只按叶名称判歧义。</summary>
    [Fact]
    public void DifferentParentsKeepDistinctParameters()
    {
        ReportDocument report = new() { Parameters = [new() { Name = "A", Parameters = [new() { Name = "Amount" }] },
            new() { Name = "B", Parameters = [new() { Name = "Amount" }] }] };
        Assert.Empty(DesignerExpressionReferences.Check(report, null, "[Parameters.A.Amount] + [Parameters.B.Amount]"));
    }

    /// <summary>风险提示不能因任何重名声明崩溃，也不能挑一个重名默认值作风险判断或输出值。</summary>
    [Theory]
    [InlineData("[Parameters.Amount]")][InlineData("1")]
    public void DefaultRiskDoesNotChooseDuplicate(string expression)
    {
        Assert.Empty(DesignerExpressionReferences.DescribeDefaultParameterRisks(Create("amount"), expression));
    }

    /// <summary>安全样例返回可操作的歧义说明，不采用先写/后写覆盖结果作为成功值。</summary>
    [Fact]
    public async Task SafeSampleRejectsAmbiguousParameter()
    {
        var result = await DesignerExpressionSample.EvaluateAsync(Create("Amount"), null, "[Parameters.Amount]", "{}");
        Assert.False(result.Succeeded); Assert.Contains("完整路径", result.Error); Assert.Null(result.DisplayValue);
    }

    /// <summary>生产fx引用面板能返回确定诊断，不让风险提示ToDictionary异常遮住面板。</summary>
    [Fact]
    public void ActualEditorReferencePanelDoesNotThrow()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        DesignerState state = new(); state.Report.Parameters = Create("Amount").Parameters;
        using ExpressionEditor editor = new(); typeof(ExpressionEditor).GetProperty("State", flags)!.SetValue(editor, state);
        typeof(ExpressionEditor).GetProperty("Value", flags)!.SetValue(editor, "[Parameters.Amount]");
        typeof(ExpressionEditor).GetMethod("Open", flags)!.Invoke(editor, null);
        var issues = Assert.IsAssignableFrom<IReadOnlyList<DesignerExpressionReferenceIssue>>(typeof(ExpressionEditor).GetProperty("ReferenceIssues", flags)!.GetValue(editor));
        Assert.Equal("PARAMETER_SCHEMA_INVALID", Assert.Single(issues).Code);
    }

    /// <summary>字段中Parameters形状不是参数，字符串/注释也不制造重名引用错误。</summary>
    [Fact]
    public void NonParameterCodeAndProtectedTextDoNotBecomeAmbiguous()
    {
        var report = Create("Amount"); report.DataSources = [new() { Name = "Rows", Fields = [new() { Name = "Parameters.Amount" }] }];
        var issue = Assert.Single(DesignerExpressionReferences.Check(report, "Rows", "[Fields.Parameters.Amount] + \"[Parameters.Amount]\" /* [Parameters.Amount] */"));
        Assert.Equal("PARAMETER_SCHEMA_INVALID", issue.Code);
    }

    /// <summary>非法参数不使目录崩溃：不列部分参数，但字段/函数与矩阵变量目录仍可展示。</summary>
    [Fact]
    public void CatalogDoesNotExposePartialInvalidTree()
    {
        var report = Create("Amount"); report.DataSources = [new() { Name = "Rows", Fields = [new() { Name = "Value" }] }];
        var items = DesignerExpressionCatalog.Build(report, "Rows"); Assert.DoesNotContain(items, item => item.Category == "参数");
        Assert.Contains(items, item => item.Snippet == "[Rows.Value]"); Assert.Contains(items, item => item.Category == "函数");
        var matrix = DesignerExpressionCatalog.BuildMatrixCondition(report, "Matrix1");
        Assert.DoesNotContain(matrix, item => item.Category == "参数"); Assert.Contains(matrix, item => item.Snippet == "Matrix1.AggregateValue");
        Assert.Throws<InvalidOperationException>(() => ReportParameterTree.Enumerate(report.Parameters));
    }

    /// <summary>空名、空节点、共享/循环、深度和节点预算均由核心拒绝，设计期只转固定原因且不暴露部分树。</summary>
    [Theory]
    [InlineData("blank")][InlineData("nullNode")][InlineData("shared")][InlineData("cycle")][InlineData("depth")][InlineData("budget")]
    public async Task CoreStructuralRejectionsBecomeSafeDesignFailures(string kind)
    {
        ReportParameter root = new() { Name = "Root" }; ReportDocument report = new() { Parameters = [root] };
        if (kind == "blank") root.Name = " ";
        if (kind == "nullNode") report.Parameters.Add(null!);
        if (kind == "shared") report.Parameters.Add(root);
        if (kind == "cycle") root.Parameters.Add(root);
        if (kind == "depth") { var node = root; for (int i = 0; i < ReportParameterTree.MaximumDepth; i++) { ReportParameter child = new() { Name = "Child" }; node.Parameters.Add(child); node = child; } }
        if (kind == "budget") report.Parameters = Enumerable.Range(0, ReportParameterTree.MaximumNodes + 1).Select(i => new ReportParameter { Name = "P" + i }).ToList();
        var issue = Assert.Single(DesignerExpressionReferences.Check(report, null, "1")); Assert.Equal("PARAMETER_SCHEMA_INVALID", issue.Code);
        Assert.Empty(DesignerExpressionReferences.DescribeDefaultParameterRisks(report, "1"));
        Assert.DoesNotContain(DesignerExpressionCatalog.Build(report, null), item => item.Category == "参数");
        var sample = await DesignerExpressionSample.EvaluateAsync(report, null, "1", "{}"); Assert.False(sample.Succeeded); Assert.Contains("参数树结构无效", sample.Error);
    }

    private static ReportDocument Create(string secondName) => new() { Parameters = [new() { Name = "Amount", DataType = "Decimal", DefaultValue = "不应展示值一" },
        new() { Name = secondName, DataType = "Boolean", DefaultValue = "不应展示值二" }] };
}
