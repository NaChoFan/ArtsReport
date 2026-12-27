using System.Reflection;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using Microsoft.AspNetCore.Components;

namespace ArtsReport.Tests.Designer.Expressions;

/// <summary>验证表达式候选项的上下文、结构诊断与单次提交边界。</summary>
public sealed class DesignerExpressionEditorTests
{
    /// <summary>字段只取当前启用数据源，显示别名但插入内部名，参数与页码使用运行时规范。</summary>
    [Fact]
    public void CatalogRespectsBindingAndEnabledFields()
    {
        ReportDocument report = new();
        report.DataSources.Add(new() { Name = "Orders", Alias = "订单", Fields = [
            new() { Name = "Amount", DisplayName = "金额", DataType = "Decimal" },
            new() { Name = "Secret", Enabled = false }] });
        report.DataSources.Add(new() { Name = "Other", Fields = [new() { Name = "Wrong" }] });
        report.Parameters.Add(new() { Name = "Year", DisplayName = "年份" });
        var items = DesignerExpressionCatalog.Build(report, "Orders");
        Assert.Contains(items, item => item.Snippet == "[Orders.Amount]" && item.Name.Contains("金额"));
        Assert.DoesNotContain(items, item => item.Snippet.Contains("Secret") || item.Snippet.Contains("Wrong"));
        Assert.Contains(items, item => item.Snippet == "[Parameters.Year]");
        Assert.Contains(items, item => item.Snippet == "[Page#]");
        Assert.DoesNotContain(DesignerExpressionCatalog.Build(report, null), item => item.Category == "字段");
    }

    /// <summary>插入替换选区而非总追加到末尾，越界输入安全收敛。</summary>
    [Fact]
    public void InsertionReplacesSelection()
    {
        DesignerExpressionDraft draft = new() { Text = "Sum(old)" };
        int caret = draft.Insert("[Fields.Amount]", 4, 7);
        Assert.Equal("Sum([Fields.Amount])", draft.Text);
        Assert.Equal(19, caret);
        draft.Insert("x", 100, 200);
        Assert.EndsWith("x", draft.Text);
    }

    /// <summary>引号内的括号不参与结构校验，转义和单双引号均保持正确。</summary>
    [Theory]
    [InlineData("Sum([Fields.Amount])", true)]
    [InlineData("Upper(\"a)b[\")", true)]
    [InlineData("Upper('it''s]')", true)]
    [InlineData("([Fields.Amount)]", false)]
    [InlineData("[Fields.Amount", false)]
    [InlineData("Upper(\"abc)", false)]
    public void StructureValidationIsQuoteAware(string expression, bool valid)
    {
        Assert.Equal(valid, new DesignerExpressionDraft { Text = expression }.CheckStructure() is null);
    }

    /// <summary>生产组件在草稿阶段不通知模型；取消零提交，确认只提交一次并可单步撤销。</summary>
    [Fact]
    public async Task DraftCommitIsOneUndoStepAndCancelIsNoOp()
    {
        DesignerState state = new();
        state.AddText();
        TextObject text = Assert.IsType<TextObject>(state.SelectedComponent);
        int commits = 0;
        ExpressionEditor editor = new();
        // 生产fx始终由依赖注入提供设计状态；直接构造的测试也必须验证同一报告归属保护。
        typeof(ExpressionEditor).GetProperty("State", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(editor, state);
        typeof(ExpressionEditor).GetProperty(nameof(ExpressionEditor.Value))!.SetValue(editor, text.Expression);
        typeof(ExpressionEditor).GetProperty(nameof(ExpressionEditor.ValueChanged))!.SetValue(editor,
            EventCallback.Factory.Create<string>(this, value => {
                commits++;
                state.CaptureEditSnapshot();
                text.Expression = value;
                state.MarkChanged();
            }));
        Call(editor, "Open");
        Draft(editor).Text = "[Page]";
        Call(editor, "Cancel");
        Assert.Equal(0, commits);
        Call(editor, "Open");
        Draft(editor).Text = "[Page";
        await (Task)Call(editor, "ApplyAsync")!;
        Assert.Equal(0, commits);
        Draft(editor).Text = "[Page]";
        await (Task)Call(editor, "ApplyAsync")!;
        Assert.Equal(1, commits);
        Assert.Equal("[Page]", text.Expression);
        await state.UndoAsync();
        Assert.True(string.IsNullOrEmpty(Assert.IsType<TextObject>(state.SelectedComponent).Expression));
    }

    private static DesignerExpressionDraft Draft(ExpressionEditor editor) => (DesignerExpressionDraft)typeof(ExpressionEditor)
        .GetField("_draft", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(editor)!;
    private static object? Call(ExpressionEditor editor, string name) => typeof(ExpressionEditor)
        .GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(editor, null);

    /// <summary>表达式编辑界面不展示测试用样例试算控件；草稿修改与取消不提交模型。</summary>
    [Fact]
    public async Task SampleIsTransientAndNeverCommitsModel()
    {
        DesignerState state = new();
        state.Report.DataSources.Clear();
        state.Report.DataSources.Add(new() { Name = "Rows", Fields = [new() { Name = "Amount", DataType = "Decimal" }] });
        var result = await DesignerExpressionSample.EvaluateAsync(state.Report, "Rows", "[Fields.Amount]*2", "{\"Amount\":7}");
        Assert.True(result.Succeeded);
        Assert.Equal("14", result.DisplayValue);
        ExpressionEditor editor = new();
        typeof(ExpressionEditor).GetProperty("State", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(editor, state);
        typeof(ExpressionEditor).GetProperty(nameof(ExpressionEditor.Value))!.SetValue(editor, "[Fields.Amount]*2");
        typeof(ExpressionEditor).GetProperty(nameof(ExpressionEditor.DataSourceName))!.SetValue(editor, "Rows");
        int commits = 0;
        typeof(ExpressionEditor).GetProperty(nameof(ExpressionEditor.ValueChanged))!.SetValue(editor,
            EventCallback.Factory.Create<string>(this, _ => commits++));
        Call(editor, "Open");
        typeof(ExpressionEditor).GetMethod("EditDraft", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(editor, [new ChangeEventArgs { Value = "[Fields.Amount]*3" }]);
        Call(editor, "Cancel");
        Assert.Equal(0, commits);
        Call(editor, "Open");
        Assert.Equal("[Fields.Amount]*2", Draft(editor).Text);
    }
}
