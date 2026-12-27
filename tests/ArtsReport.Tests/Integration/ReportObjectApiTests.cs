using System.Text;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Integration;

/// <summary>工厂/名称查找/清理的接入回归，不创建窗口或打印。</summary>
public sealed class ReportObjectApiTests
{
    private const string Template = """
        {"name":"对象入口","pages":[{"name":"Page1","bands":[{"name":"Title","kind":"ReportTitle","height":20,"components":[{"$type":"text","name":"Label","text":"原始文字","width":120,"height":10}]}]}]}
        """;

    /// <summary>三个工厂均通过真实JSON/XML/FRX内容创建实例，输入流不被关闭。</summary>
    [Theory]
    [InlineData("report.json")]
    [InlineData("report.xml")]
    [InlineData("report.frx")]
    public async Task FactoriesLoadAllTemplateFormats(string fileName)
    {
        using Report source = await Report.FromStringAsync(Template);
        string content = await source.SaveToStringAsync(fileName);
        using Report fromString = await Report.FromStringAsync(content, fileName);
        Assert.Equal("对象入口", fromString.Document.Name);
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(content));
        using Report fromStream = await Report.FromStreamAsync(stream, fileName);
        Assert.True(stream.CanRead); Assert.Equal("对象入口", fromStream.Document.Name);
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + Path.GetExtension(fileName));
        try
        {
            await File.WriteAllTextAsync(path, content);
            using Report fromFile = await Report.FromFileAsync(path); Assert.Equal("对象入口", fromFile.Document.Name);
            Assert.IsType<TextObject>(fromFile.FindObject("label"));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    /// <summary>失败不占有外部流，预取消在文件/内容访问前返回。</summary>
    [Fact]
    public async Task FactoryFailureAndPreCancellationAreExplicit()
    {
        using MemoryStream bad = new(Encoding.UTF8.GetBytes("bad"));
        await Assert.ThrowsAnyAsync<Exception>(() => Report.FromStreamAsync(bad, "bad.json")); Assert.True(bad.CanRead);
        using CancellationTokenSource canceled = new(); canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Report.FromFileAsync("never-open-missing.json", canceled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Report.FromStringAsync("bad", cancellationToken: canceled.Token));
    }

    /// <summary>查找返回原页面/带/嵌套组件和字典对象，可修改模型并走真实布局导出。</summary>
    [Fact]
    public async Task FindObjectTraversesContainersAndReturnsModelReferences()
    {
        using Report report = await Report.FromStringAsync(Template);
        ContainerObject container = new() { Name = "Box", Width = 130, Height = 12, Components = [new TextObject { Name = "Nested", Width = 120, Height = 10, Text = "嵌套文字" }] };
        report.Document.Pages[0].Bands[0].Components.Add(container);
        ReportParameter parameter = new() { Name = "Parameter1" }; report.Document.Parameters.Add(parameter);
        ReportDataSource source = new() { Name = "Source1", Alias = "只用于数据源别名", Enabled = false }; report.Document.DataSources.Add(source);
        ReportDataRelation relation = new() { Name = "Relation1", Enabled = false }; report.Document.DataRelations.Add(relation);
        ReportStyle style = new() { Name = "Style1" }; report.Document.Styles.Add(style);
        Assert.Same(report.Document.Pages[0], report.FindObject("PAGE1")); Assert.Same(report.Document.Pages[0].Bands[0], report.FindObject("title"));
        Assert.Same(container, report.FindObject("box")); Assert.Same(parameter, report.FindObject("parameter1")); Assert.Same(source, report.FindObject("Source1"));
        Assert.Same(relation, report.FindObject("Relation1")); Assert.Same(style, report.FindObject("Style1"));
        Assert.Null(report.FindObject("Missing")); Assert.Null(report.FindObject(source.Alias!));
        Assert.IsType<TextObject>(report.FindObject("nested")).Text = "通过查找修改";
        string html = Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content);
        Assert.Contains("通过查找修改", html);
    }

    /// <summary>重名按模型先序取首个，容器循环引用不会使未知名称查找无限循环。</summary>
    [Fact]
    public async Task FindObjectHasDeterministicOrderingAndCycleGuard()
    {
        using Report report = await Report.FromStringAsync(Template);
        TextObject first = Assert.IsType<TextObject>(report.FindObject("Label"));
        ContainerObject cycle = new() { Name = "Cycle", Components = [new TextObject { Name = "Label" }] };
        cycle.Components.Add(cycle); report.Document.Pages[0].Bands[0].Components.Add(cycle);
        Assert.Same(first, report.FindObject("Label")); Assert.Null(report.FindObject("NotFound"));
    }

    /// <summary>Clear清除准备、定义和运行绑定，仍能重新加载；不释放注入窗口适配器。</summary>
    [Fact]
    public async Task ClearResetsDataAndPreparedStateButKeepsHostAdapter()
    {
        using Report report = await Report.FromStringAsync(Template);
        NoWindows windows = new(); report.Windows = windows;
        report.Document.DataSources.Add(new() { Name = "Items" });
        report.RegisterJsonData("Items", "[]"); report.SetParameterValue("Secret", "不应保留");
        await report.PrepareAsync(); Assert.True(report.IsPrepared);
        report.Clear(); Assert.Same(windows, report.Windows); Assert.Empty(report.Document.Pages); Assert.Empty(report.Document.Parameters);
        Assert.Empty(report.Document.DataSources); Assert.False(report.IsPrepared); Assert.Null(report.GetParameterValue("Secret"));
        await report.LoadFromStringAsync(Template); report.Document.DataSources.Add(new() { Name = "Items" });
        await Assert.ThrowsAnyAsync<Exception>(() => report.PrepareAsync());
        report.RegisterJsonData("Items", "[]"); await report.PrepareAsync(); Assert.True(report.IsPrepared);
        report.Dispose(); Assert.Throws<ObjectDisposedException>(() => report.Clear());
    }

    private sealed class NoWindows : IReportWindowService
    {
        public Task ShowAsync(Report report, CancellationToken cancellationToken = default) => throw new InvalidOperationException("不允许打开窗口。");
        public Task DesignAsync(Report report, CancellationToken cancellationToken = default) => throw new InvalidOperationException("不允许打开窗口。");
    }
}
