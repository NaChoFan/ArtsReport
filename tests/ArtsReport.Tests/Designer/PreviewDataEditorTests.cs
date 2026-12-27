using ArtsReport.Tests.Fixtures;
using System.Reflection;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArtsReport.Tests.Designer;

/// <summary>可见临时数据入口复用正式状态链，确认、撤下和跨文档草稿隔离均不改变模板。</summary>
public sealed class PreviewDataEditorTests
{
    private const string Template = """{"dataSources":[{"name":"Rows","kind":"Sql","query":"不执行","fields":[{"name":"Name"}]}],"pages":[{"bands":[{"kind":"Data","height":20,"dataSourceName":"Rows","components":[{"$type":"text","width":60,"height":8,"expression":"[Fields.Name]"}]}]}]}""";
    private const string Data = """{"version":1,"dataSources":{"Rows":[{"Name":"EDITOR_ONLY"}]}}""";

    private static async Task<(DesignerState State, PreviewDataEditor Editor)> CreateAsync()
    {
        DesignerState state = new();
        await state.OpenTemplateAsync(Template, "report.json");
        PreviewDataEditor editor = new();
        typeof(PreviewDataEditor).GetProperty("State", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(editor, state);
        Call(editor, "OnParametersSet");
        return (state, editor);
    }

    private static object? Call(PreviewDataEditor editor, string name, params object[] args) =>
        typeof(PreviewDataEditor).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(editor, args);
    private static string Draft(PreviewDataEditor editor) => (string)typeof(PreviewDataEditor)
        .GetField("_json", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(editor)!;
    private static void Input(PreviewDataEditor editor, string json = Data)
    {
        Call(editor, "Edit", new ChangeEventArgs { Value = json });
        Call(editor, "Confirm", new ChangeEventArgs { Value = true });
    }

    /// <summary>必须明确确认，输入变化撤下确认；成功清框且真实HTML消费临时数据，不进保存点。</summary>
    [Fact]
    public async Task ExplicitConfirmationRequiredAndSuccessClearsInput()
    {
        var (state, editor) = await CreateAsync();
        string before = await state.CaptureSavePointAsync();
        Call(editor, "Edit", new ChangeEventArgs { Value = Data });
        await (Task)Call(editor, "ApplyAsync")!;
        Assert.False(state.RequiresPreviewData);
        Call(editor, "Confirm", new ChangeEventArgs { Value = true });
        Call(editor, "Edit", new ChangeEventArgs { Value = Data });
        await (Task)Call(editor, "ApplyAsync")!;
        Assert.False(state.RequiresPreviewData);
        Call(editor, "Confirm", new ChangeEventArgs { Value = true });
        await (Task)Call(editor, "ApplyAsync")!;
        Assert.Equal(string.Empty, Draft(editor));
        Assert.Contains("EDITOR_ONLY", await state.PreviewHtmlAsync());
        Assert.Equal(before, await state.CaptureSavePointAsync());
        Assert.False(state.HasUnsavedChanges);
    }

    /// <summary>迟到点击即使尚未重绘也不能把旧草稿套到新报告，后续生命周期清理不依赖用户点击。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ScopeChangeDropsDraftWithoutReauthorizing(bool lifecycle)
    {
        var (state, editor) = await CreateAsync();
        Input(editor);
        await state.OpenTemplateAsync(Template, "other.json");
        if (lifecycle) Call(editor, "OnParametersSet");
        else await (Task)Call(editor, "ApplyAsync")!;
        Assert.Equal(string.Empty, Draft(editor));
        Assert.False(state.RequiresPreviewData);
    }

    /// <summary>坏替换清框且撤旧输出；撤下按钮保持受控锁定，重新输入可恢复正式预览。</summary>
    [Fact]
    public async Task BadReplacementAndRevokeNeverFallBack()
    {
        var (state, editor) = await CreateAsync();
        Input(editor); await (Task)Call(editor, "ApplyAsync")!;
        Assert.Contains("EDITOR_ONLY", await state.PreviewHtmlAsync());
        Input(editor, "bad"); await (Task)Call(editor, "ApplyAsync")!;
        Assert.Equal(string.Empty, Draft(editor));
        Assert.Null(state.PreviewHtml);
        Assert.True(state.RequiresPreviewData);
        Input(editor); await (Task)Call(editor, "ApplyAsync")!;
        Call(editor, "Revoke");
        Assert.Equal(string.Empty, await state.PreviewHtmlAsync());
        Assert.Contains("授权已失效", state.ErrorMessage);
        Input(editor); await (Task)Call(editor, "ApplyAsync")!;
        Assert.Contains("EDITOR_ONLY", await state.PreviewHtmlAsync());
    }

    /// <summary>撤销后输入框不保留旧草稿，显式重供无需关闭设计器即可恢复正式HTML预览。</summary>
    [Fact]
    public async Task UndoCanBeReauthorizedFromVisibleEditor()
    {
        var (state, editor) = await CreateAsync();
        Input(editor); await (Task)Call(editor, "ApplyAsync")!;
        state.SelectBand(state.Report.Pages[0].Bands[0]);
        state.AddText();
        Input(editor); // 模拟撤销前尚未应用的另一份草稿。
        await state.UndoAsync();
        Call(editor, "OnParametersSet");
        Assert.Equal(string.Empty, Draft(editor));
        Assert.Equal(string.Empty, await state.PreviewHtmlAsync());
        Assert.True(state.RequiresPreviewData);
        Input(editor); await (Task)Call(editor, "ApplyAsync")!;
        Assert.Contains("EDITOR_ONLY", await state.PreviewHtmlAsync());
    }

    /// <summary>选择文件只填充草稿，旧确认不沿用；重新确认后预览，不写入模板。</summary>
    [Fact]
    public async Task FileRequiresNewConfirmation()
    {
        var (state, editor) = await CreateAsync();
        var before = await state.CaptureSavePointAsync();
        Input(editor);
        await (Task)Call(editor, "ReadFileAsync", new InputFileChangeEventArgs([new PreviewFile()]))!;
        Assert.Equal(Data, Draft(editor));
        await (Task)Call(editor, "ApplyAsync")!;
        Assert.False(state.RequiresPreviewData);
        Call(editor, "Confirm", new ChangeEventArgs { Value = true });
        await (Task)Call(editor, "ApplyAsync")!;
        Assert.Empty(Draft(editor));
        Assert.Contains("EDITOR_ONLY", await state.PreviewHtmlAsync());
        Assert.Equal(before, await state.CaptureSavePointAsync());
    }

    private sealed class PreviewFile : IBrowserFile
    {
        string IBrowserFile.Name => "预览数据.txt";
        DateTimeOffset IBrowserFile.LastModified => DateTimeOffset.UnixEpoch;
        long IBrowserFile.Size => System.Text.Encoding.UTF8.GetByteCount(Data);
        string IBrowserFile.ContentType => "text/plain";
        Stream IBrowserFile.OpenReadStream(long maxAllowedSize, CancellationToken cancellationToken) =>
            new MemoryStream(System.Text.Encoding.UTF8.GetBytes(Data));
    }

    /// <summary>生成的草稿只列出当前启用的内部表名，不能挪用旧数据、参数值、来源或停用表。</summary>
    /// <returns>核对已授权会话生成空表结构、保留用户输入和不改变预览的任务。</returns>
    [Fact]
    public async Task EmptyDraftUsesOnlyEnabledSourceNamesAndPreservesAppliedData()
    {
        var (state, editor) = await CreateAsync();
        state.Report.DataSources.Add(new() { Name = "处方明细", Enabled = true });
        state.Report.DataSources.Add(new() { Name = "停用", Enabled = false });
        const string rows = """{"version":1,"dataSources":{"Rows":[{"Name":"EDITOR_ONLY"}],"处方明细":[]}}""";
        Assert.True(await state.ApplyPreviewDataAsync(rows));
        Call(editor, "FillEmptyTables");
        string draft = Draft(editor);
        Assert.Contains("处方明细", draft);
        Assert.DoesNotContain("停用", draft);
        Assert.DoesNotContain("EDITOR_ONLY", draft);
        Assert.DoesNotContain("不执行", draft);
        using var document = System.Text.Json.JsonDocument.Parse(draft);
        Assert.Equal(1, document.RootElement.GetProperty("version").GetInt32());
        var sources = document.RootElement.GetProperty("dataSources");
        Assert.Empty(sources.GetProperty("Rows").EnumerateArray());
        Assert.Empty(sources.GetProperty("处方明细").EnumerateArray());
        Call(editor, "Edit", new ChangeEventArgs { Value = "未完成的草稿" });
        Call(editor, "FillEmptyTables");
        Assert.Equal("未完成的草稿", Draft(editor));
        Assert.Contains("EDITOR_ONLY", await state.PreviewHtmlAsync());
        Assert.False(state.HasUnsavedChanges);
    }

    /// <summary>真实Razor渲染包含明确脱敏提示、确认与受限输入，默认没有填入旧会话JSON。</summary>
    [Fact]
    public async Task RealMarkupContainsConsentAndNoSessionValues()
    {
        var (state, _) = await CreateAsync();
        Assert.True(await state.ApplyPreviewDataAsync(Data));
        using var services = new ServiceCollection().AddLogging().AddSingleton(state)
            .AddSingleton<Microsoft.JSInterop.IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using HtmlRenderer renderer = new(services, services.GetRequiredService<ILoggerFactory>());
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<PreviewDataEditor>()).ToHtmlString());
        html = System.Net.WebUtility.HtmlDecode(html);
        Assert.Contains("我确认仅提供合成或已脱敏的数据", html);
        Assert.Contains("maxlength=\"1048576\"", html);
        Assert.Contains("应用临时数据", html);
        Assert.Contains("生成空表 JSON", html);
        Assert.Contains("已加载临时数据", html);
        Assert.Contains("type=\"file\"", html);
        Assert.DoesNotContain("版本1数据与参数信封", html);
        Assert.Contains("不是对当前数据的自动检测结果", html);
        Assert.Contains("父键重复时保留第一条匹配行", html);
        Assert.Contains("不要用 null 随意补齐缺失键", html);
        Assert.DoesNotContain("EDITOR_ONLY", html);
    }
}
