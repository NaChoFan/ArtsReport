using System.Net;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArtsReport.Tests.Matrices;

/// <summary>验证高级矩阵指标编辑、排序依据切换和真实 Razor 控件。</summary>
public sealed class DesignerMatrixMeasureTests
{
    /// <summary>首项复用已有单指标，后续为计数。换序只改变顺序，删除全部后单指标仍可恢复。</summary>
    [Fact]
    public void AddAndMovePreserveSingleValueAndValidateTitles()
    {
        var matrix = new MatrixObject { ValueExpression = "[Fields.Amount]", AggregateKind = MatrixAggregateKind.Average };
        DesignerMatrixMeasures.Add(matrix);
        DesignerMatrixMeasures.Add(matrix);
        var first = matrix.RowMeasures[0];
        var second = matrix.RowMeasures[1];
        Assert.Equal(matrix.ValueExpression, first.ValueExpression);
        Assert.Equal(MatrixAggregateKind.Average, first.AggregateKind);
        Assert.Equal(MatrixAggregateKind.Count, second.AggregateKind);
        Assert.Empty(DesignerMatrixMeasures.Validate(matrix));
        DesignerMatrixMeasures.Move(matrix, second, -1);
        Assert.Same(second, matrix.RowMeasures[0]);
        first.Title = second.Title;
        Assert.NotEmpty(DesignerMatrixMeasures.Validate(matrix));
        matrix.RowMeasures.Clear();
        Assert.Equal("[Fields.Amount]", matrix.ValueExpression);
        Assert.Equal(MatrixAggregateKind.Average, matrix.AggregateKind);
    }

    /// <summary>无值输入的计数指标仍显示标题、精度和顺序控件，无需建立数据库连接或脚本上下文。</summary>
    /// <returns>实际 Razor 静态渲染结果的检查任务。</returns>
    [Fact]
    public async Task EditorShowsControlsForLoadedCountMeasure()
    {
        var matrix = new MatrixObject
        {
            RowMeasures = [new() { Title = "销售笔数", AggregateKind = MatrixAggregateKind.Count }],
        };
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object?> { ["Matrix"] = matrix });
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
            WebUtility.HtmlDecode((await renderer.RenderComponentAsync<MatrixRowMeasureEditor>(parameters)).ToHtmlString()));
        Assert.Contains("添加指标", html);
        Assert.Contains("销售笔数", html);
        Assert.Contains("小数位数", html);
        Assert.Contains("上移", html);
        Assert.DoesNotContain("指标表达式", html);
    }
}
