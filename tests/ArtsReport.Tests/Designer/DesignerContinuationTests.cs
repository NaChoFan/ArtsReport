using System.Globalization;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Designer;

/// <summary>仅使用会话中的合成行，核对断打预览、导出、旧链接撤销和文档隔离。</summary>
public sealed class DesignerContinuationTests
{
    private const string Template = """
        {"dataSources":[{"name":"Rows","kind":"Sql","source":"不连接","query":"不执行","fields":[{"name":"Name"}]}],
         "pages":[{"bands":[
           {"name":"Heading","kind":"PageHeader","height":10,"components":[{"$type":"text","width":60,"height":8,"text":"ORIGINAL_HEADER"}]},
           {"name":"Detail","kind":"Data","dataSourceName":"Rows","height":10,
            "components":[{"$type":"text","width":60,"height":8,"expression":"[Fields.Name]"}]}]}]}
        """;
    private const string Data = """{"version":1,"dataSources":{"Rows":[{"Name":"ROW_ONE"},{"Name":"ROW_TWO"}]}}""";

    /// <summary>行号和绝对位置可以落在同一个纸面坐标，已印记录数与位置独立。退出时立即移除全部断打下载。</summary>
    /// <param name="startRow">纸面行号，空引用表示绝对位置。</param>
    /// <param name="skip">传入数据中已印的条数。</param>
    /// <returns>生成内存 HTML 和 SVG 并核对内容的任务。</returns>
    [Theory]
    [InlineData(4, 1)]
    [InlineData(null, 0)]
    public async Task PreviewAndExportShareOnlyTheCurrentContinuation(int? startRow, int skip)
    {
        DesignerState state = new();
        await state.OpenTemplateWithPreviewDataAsync(Template, "draft.json", Data);
        string saved = await state.CaptureSavePointAsync();
        Assert.Contains("ORIGINAL_HEADER", await state.PreviewHtmlAsync());
        Assert.NotEmpty(await state.ExportSvgDataUrlAsync());
        state.SetContinuation(new PrintContinuation
        {
            SkipRows = skip, StartRow = startRow, TopMillimeters = startRow is null ? 32.5 : 10, RowHeightMillimeters = 7.5,
        });
        Assert.Null(state.PreviewHtml);
        Assert.Null(state.SvgDataUrl);
        string html = await state.PreviewHtmlAsync();
        Assert.Null(state.ErrorMessage);
        string position = LayoutUnitConverter.MillimetersToPixels(32.5).ToString("0.###", CultureInfo.InvariantCulture);
        Assert.Contains($"top:{position}px", html);
        string url = await state.ExportSvgDataUrlAsync();
        Assert.Null(state.ErrorMessage);
        string svg = Encoding.UTF8.GetString(Convert.FromBase64String(url[(url.IndexOf(',') + 1)..]));
        XNamespace ns = "http://www.w3.org/2000/svg";
        var svgDocument = XDocument.Parse(svg);
        var clip = Assert.Single(svgDocument.Descendants(ns + "clipPath"), element =>
            ((string?)element.Attribute("id"))?.StartsWith("continuation-", StringComparison.Ordinal) == true);
        Assert.Equal(position, (string?)clip.Element(ns + "rect")?.Attribute("y"));
        Assert.Contains(svgDocument.Descendants(ns + "g"), group =>
            (string?)group.Attribute("clip-path") == $"url(#{(string?)clip.Attribute("id")})" && group.Value.Contains("ROW_TWO", StringComparison.Ordinal));
        foreach (string content in new[] { html, svg })
        {
            Assert.DoesNotContain("ORIGINAL_HEADER", content);
            Assert.Equal(skip == 0, content.Contains("ROW_ONE", StringComparison.Ordinal));
            Assert.Contains("ROW_TWO", content);
        }
        Assert.Equal(saved, await state.CaptureSavePointAsync());
        Assert.False(state.HasUnsavedChanges);
        state.SetContinuation(null);
        Assert.Null(state.PreviewHtml);
        Assert.Null(state.SvgDataUrl);
        string normal = await state.PreviewHtmlAsync();
        Assert.Contains("ORIGINAL_HEADER", normal);
        Assert.Contains("ROW_ONE", normal);
    }

    /// <summary>非法输入不得替换当前设置，超出明细行数不得回退成全量输出。新模板与撤销不会恢复旧纸面设置。</summary>
    /// <returns>验证切换、预览授权与失败行为的任务。</returns>
    [Fact]
    public async Task InvalidInputAndTemplateChangesNeverReuseAnotherJobsOutput()
    {
        DesignerState state = new();
        await state.OpenTemplateWithPreviewDataAsync(Template, "first.json", Data);
        state.SetContinuation(new() { TopMillimeters = 40, SkipRows = 1 });
        string previous = await state.PreviewHtmlAsync();
        Assert.Contains("ROW_TWO", previous);
        Assert.Throws<ArgumentOutOfRangeException>(() => state.SetContinuation(new() { StartRow = 0 }));
        Assert.Equal(previous, state.PreviewHtml);
        state.SetContinuation(new() { TopMillimeters = 20, SkipRows = 2 });
        Assert.Empty(await state.PreviewHtmlAsync());
        Assert.NotNull(state.ErrorMessage);
        Assert.Null(state.PreviewHtml);
        await state.OpenTemplateWithPreviewDataAsync(Template, "second.json", Data);
        Assert.Null(state.Continuation);
        Assert.Contains("ROW_ONE", await state.PreviewHtmlAsync());
        state.SetContinuation(new() { TopMillimeters = 40, SkipRows = 1 });
        await state.UndoAsync();
        Assert.Null(state.Continuation);
        Assert.Null(state.PreviewHtml);
        Assert.True(state.RequiresPreviewData);
    }
}
