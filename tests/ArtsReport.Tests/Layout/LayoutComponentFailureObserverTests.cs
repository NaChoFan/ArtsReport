using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Layout;

/// <summary>可选归属观察器不能改变默认布局异常身份，不把取消包装成组件错误。</summary>
public sealed class LayoutComponentFailureObserverTests
{
    /// <summary>普通单元格先报告实际Table/Cell，再由组件入口报告Table，异常实例不变。</summary>
    [Fact]
    public async Task TableCellObserverPrecedesComponentAndKeepsIdentity()
    {
        TableCell cell = new() { Expression = "failure" };
        TableObject table = new() { Width = 60, Height = 8, Columns = [new() { Width = 60 }], Rows = [new() { Height = 8, Cells = [cell] }] };
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.Data, Height = 10, Components = [table] }] }] };
        InvalidOperationException original = new("synthetic-only"); List<string> calls = [];
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new ReportLayoutEngine().LayoutAsync(report, new()
        {
            EvaluateExpression = (_, _) => throw original,
            TableCellFailure = (owner, target, failure) => { Assert.Same(table, owner); Assert.Same(cell, target); Assert.Same(original, failure); calls.Add("cell"); },
            ComponentFailure = (owner, failure) => { Assert.Same(table, owner); Assert.Same(original, failure); calls.Add("component"); },
        }));
        Assert.Same(original, error); Assert.Equal(new[] { "cell", "component" }, calls);
    }

    /// <summary>单元格求值取消同样不通知两个观察入口。</summary>
    [Fact]
    public async Task TableCellCancellationDoesNotNotify()
    {
        TableObject table = new() { Width = 60, Height = 8, Columns = [new() { Width = 60 }], Rows = [new() { Height = 8, Cells = [new() { Expression = "cancel" }] }] };
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.Data, Height = 10, Components = [table] }] }] };
        int calls = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ReportLayoutEngine().LayoutAsync(report, new()
        {
            EvaluateExpression = (_, _) => throw new OperationCanceledException(), TableCellFailure = (_, _, _) => calls++, ComponentFailure = (_, _) => calls++,
        }));
        Assert.Equal(0, calls);
    }

    /// <summary>原异常实例继续传播，嵌套失败按内到外报告；Layout不依赖脚本异常类型或设计器。</summary>
    [Fact]
    public async Task ObserverSeesDeepestFirstAndOriginalExceptionSurvives()
    {
        TextObject text = new() { Name = "Inner", Width = 30, Height = 8, Expression = "failure" };
        ContainerObject box = new() { Name = "Box", Width = 60, Height = 15, Components = [text] };
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.Data, Height = 20, Components = [box] }] }] };
        InvalidOperationException original = new("synthetic-only"); List<ReportComponent> observed = [];
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new ReportLayoutEngine().LayoutAsync(report, new()
        {
            EvaluateExpression = (_, _) => throw original,
            ComponentFailure = (component, failure) => { Assert.Same(original, failure); observed.Add(component); },
        }));
        Assert.Same(original, error); Assert.Equal(new ReportComponent[] { text, box }, observed);
    }

    /// <summary>求值回调取消不生成失败通知，取消异常保持原样。</summary>
    [Fact]
    public async Task CancellationDoesNotNotifyComponentFailure()
    {
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.Data, Height = 10,
            Components = [new TextObject { Width = 30, Height = 8, Expression = "cancel" }] }] }] };
        int calls = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ReportLayoutEngine().LayoutAsync(report, new()
        {
            EvaluateExpression = (_, _) => throw new OperationCanceledException(), ComponentFailure = (_, _) => calls++,
        }));
        Assert.Equal(0, calls);
    }
}
