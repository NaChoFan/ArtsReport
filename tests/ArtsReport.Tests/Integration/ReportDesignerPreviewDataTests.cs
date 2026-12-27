using System.Reflection;
using ArtsReport.Data;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Integration;

namespace ArtsReport.Tests.Integration;

/// <summary>真实Integration临时数据入口至WASM正式HTML闭环，不触及业务对象、设备或持久化数据。</summary>
public sealed class ReportDesignerPreviewDataTests
{
    private const string Template = """{"dataSources":[{"name":"Rows","kind":"Sql","query":"不执行","fields":[{"name":"Name"}]}],"pages":[{"bands":[{"kind":"Data","height":20,"dataSourceName":"Rows","components":[{"$type":"text","width":60,"height":8,"expression":"[Fields.Name]"}]}]}]}""";
    private const string Data = """{"version":1,"dataSources":{"Rows":[{"Name":"EXPLICIT_ONLY"}]}}""";

    /// <summary>原生窗口实际配对入口传输显式数据，设计器可预览且模板不含值。</summary>
    [Fact]
    public async Task ExplicitInputReachesActualDesignerPreview()
    {
        using Report report = await Report.FromStringAsync(Template);
        await report.SetDesignerPreviewDataAsync(Data);
        var input = await ReadInputAsync(report);
        Assert.Equal(Data, input.Data);
        Assert.DoesNotContain("EXPLICIT_ONLY", input.Template);
        DesignerState state = new();
        await state.OpenTemplateWithPreviewDataAsync(input.Template, "report.json", input.Data!);
        Assert.Null(state.ErrorMessage);
        Assert.Contains("EXPLICIT_ONLY", await state.PreviewHtmlAsync());
    }

    /// <summary>开始替换后失败必须保持受控锁定，不静默复用旧数据或回退SQL。</summary>
    [Fact]
    public async Task BadReplacementBlocksOpenUntilExplicitReset()
    {
        using Report report = await Report.FromStringAsync(Template);
        await report.SetDesignerPreviewDataAsync(Data);
        await Assert.ThrowsAsync<ReportDataSourceException>(() => report.SetDesignerPreviewDataAsync("bad"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ReadInputAsync(report));
        await report.SetDesignerPreviewDataAsync(Data);
        Assert.Equal(Data, (await ReadInputAsync(report)).Data);
        report.ClearDesignerPreviewData();
        Assert.Null((await ReadInputAsync(report)).Data);
    }

    /// <summary>预取消不撤销已有数据，重新加载同名报告则释放旧授权。</summary>
    [Fact]
    public async Task PreCancellationPreservesButLoadAndClearRelease()
    {
        using Report report = await Report.FromStringAsync(Template);
        await report.SetDesignerPreviewDataAsync(Data);
        using CancellationTokenSource cancel = new(); cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.SetDesignerPreviewDataAsync("bad", cancel.Token));
        Assert.Equal(Data, (await ReadInputAsync(report)).Data);
        await report.LoadFromStringAsync(Template);
        Assert.Null((await ReadInputAsync(report)).Data);
        await report.SetDesignerPreviewDataAsync(Data);
        report.Clear();
        Assert.Null((await ReadInputAsync(report)).Data);
    }

    /// <summary>新建未加载不得设置数据，释放后设置/读取均拒绝。</summary>
    [Fact]
    public async Task LoadedAndLiveInstanceRequired()
    {
        using Report report = new();
        await Assert.ThrowsAsync<InvalidOperationException>(() => report.SetDesignerPreviewDataAsync(Data));
        report.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => report.SetDesignerPreviewDataAsync(Data));
    }

    /// <summary>同名源对象被替换不能借旧数据，架构缺源不能降级默认取数。</summary>
    [Fact]
    public async Task RecreatedSourceInvalidatesInput()
    {
        using Report report = await Report.FromStringAsync(Template);
        await report.SetDesignerPreviewDataAsync(Data);
        report.Document.DataSources[0] = new() { Name = "Rows" };
        await Assert.ThrowsAsync<InvalidOperationException>(() => ReadInputAsync(report));
    }

    /// <summary>设计保存替换模型后释放旧JSON，但继续要求显式数据；不能借保存悄悄退出受控模式。</summary>
    [Fact]
    public async Task DesignSaveReleasesDataButKeepsControlledRequirement()
    {
        using Report report = await Report.FromStringAsync(Template);
        string path = Path.Combine(Path.GetTempPath(), $"artsreport-preview-{Guid.NewGuid():N}.artsreport.json");
        report.FileName = path;
        try
        {
            await report.SetDesignerPreviewDataAsync(Data);
            var save = typeof(Report).GetMethod("SaveDesignerContentAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            await (Task<string>)save.Invoke(report, [Template, CancellationToken.None])!;
            Assert.DoesNotContain("EXPLICIT_ONLY", await File.ReadAllTextAsync(path));
            await Assert.ThrowsAsync<InvalidOperationException>(() => ReadInputAsync(report));
            await report.SetDesignerPreviewDataAsync(Data);
            Assert.Equal(Data, (await ReadInputAsync(report)).Data);
        }
        finally { File.Delete(path); } // 仅本测试明确创建的唯一临时文件；不触及任何ReportTemp。
    }

    // 反射只调用真实产品内部配对入口，不为测试扩大正式API。
    private static async Task<(string Template, string? Data)> ReadInputAsync(Report report)
    {
        var method = typeof(Report).GetMethod("GetDesignerInputAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Task task = (Task)method.Invoke(report, [CancellationToken.None])!;
        await task;
        object input = task.GetType().GetProperty("Result")!.GetValue(task)!;
        return ((string)input.GetType().GetProperty("TemplateContent")!.GetValue(input)!,
            (string?)input.GetType().GetProperty("PreviewDataContent")!.GetValue(input));
    }
}
