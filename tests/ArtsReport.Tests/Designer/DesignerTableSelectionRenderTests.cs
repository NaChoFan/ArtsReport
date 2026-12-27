using ArtsReport.Tests.Fixtures;
using System.Net;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace ArtsReport.Tests.Designer;

/// <summary>验证画布、状态栏和属性栏的单元格选区在每次渲染时保持一致。</summary>
public sealed class DesignerTableSelectionRenderTests
{
    /// <summary>从合并格向下扩选时包含其覆盖的两列，切回单选后应立即移除旧高亮。</summary>
    /// <returns>等待生产组件在同一个静态渲染器中完成初次显示和选区切换。</returns>
    [Fact]
    public async Task MergedRangeHighlightsMatchInspectorAndClearOnNextSelection()
    {
        DesignerState state = new();
        state.AddTable();
        var table = Assert.IsType<TableObject>(state.SelectedComponent);
        state.SelectTableCell(table, table.Rows[0].Cells[0]);
        state.SelectTableCell(table, table.Rows[0].Cells[1], extendRange: true);
        Assert.True(state.MergeSelectedTableCells());
        state.SelectTableCell(table, table.Rows[1].Cells[0], extendRange: true);

        using var services = new ServiceCollection().AddLogging().AddSingleton(state)
            .AddSingleton<IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var canvas = await renderer.RenderComponentAsync<ReportCanvas>();
            var inspector = await renderer.RenderComponentAsync<PropertyInspector>();
            string page = WebUtility.HtmlDecode(canvas.ToHtmlString());
            string panel = WebUtility.HtmlDecode(inspector.ToHtmlString());
            Assert.Equal(1, page.Split("class=\"selected-table-cell\"").Length - 1);
            Assert.Equal(2, page.Split("class=\"selected-table-range\"").Length - 1);
            Assert.Equal(2, panel.Split("class=\"range-selected\"").Length - 1);
            Assert.Contains("已选 3 格", page);
            Assert.Contains("已选 3 格", panel);

            state.SelectTableCell(table, table.Rows[1].Cells[2]);
            string refreshed = WebUtility.HtmlDecode(canvas.ToHtmlString());
            Assert.DoesNotContain("selected-table-range", refreshed);
            Assert.Contains("已选 1 格", refreshed);
        });
    }
}
