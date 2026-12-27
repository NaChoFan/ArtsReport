using System.Text;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Integration;

/// <summary>加载来源是提交事实，不是缓存有效性或文件扩展名猜测；不调用UI、打印机或业务数据库。</summary>
public sealed class ReportLoadPreparedStateTests
{
    private const string Template = """
        {"name":"加载来源测试","pages":[{"name":"P","bands":[{"name":"Title","kind":"ReportTitle","height":12,"components":[{"$type":"text","name":"Text","text":"当前模板","width":60,"height":10}]}]}]}
        """;
    private const string Prepared = """
        <preparedreport><pages><ReportPage><DataBand Height="37.8"><TextObject Name="Text" Width="226.8" Height="30.24" Text="历史快照"/></DataBand></ReportPage></pages></preparedreport>
        """;

    /// <summary>新实例为false；加载准备页不需要模板，不因预览/保存/参数变更而改变来源。</summary>
    [Fact]
    public async Task FreshPreparedLoadAndConsumptionKeepSource()
    {
        using Report report = new();
        Assert.False(report.IsLoadPrepared); Assert.False(report.IsPrepared);
        using MemoryStream input = Input(Prepared); await report.LoadPreparedAsync(input);
        Assert.True(report.IsLoadPrepared); Assert.True(report.IsPrepared);
        Assert.Throws<InvalidOperationException>(() => report.Document);
        report.SetParameter("Unused", "值");
        await report.RenderPreparedAsync(RenderFormat.Html);
        using MemoryStream output = new(); await report.SavePreparedAsync(output);
        Assert.True(output.Length > 0); Assert.True(report.IsLoadPrepared);
        Assert.True(input.CanRead); Assert.True(output.CanWrite);
    }

    /// <summary>所有正文/流模板加载入口共用提交点，不按调用者提供的扩展名猜测加载来源。</summary>
    [Theory]
    [InlineData("content")]
    [InlineData("string")]
    [InlineData("stream")]
    [InlineData("clear")]
    public async Task TemplateReplacementOrClearResetsSource(string entry)
    {
        using Report report = new(); using MemoryStream input = Input(Prepared);
        await report.LoadPreparedAsync(input); Assert.True(report.IsLoadPrepared);
        if (entry == "content") await report.LoadContentAsync(Template, "report.json");
        else if (entry == "string") await report.LoadFromStringAsync(Template);
        else if (entry == "stream") { using MemoryStream template = Input(Template); await report.LoadAsync(template, "report.json"); }
        else report.Clear();
        Assert.False(report.IsLoadPrepared);
        // 换模板保留旧页以支持跨模板追加；只有Clear才同时清空缓存。
        Assert.Equal(entry != "clear", report.IsPrepared);
    }

    /// <summary>重新准备/追加是生成操作，不伪装成加载模板；成功与预取消失败都保持最近加载来源。</summary>
    [Fact]
    public async Task PreparingDoesNotRewriteLoadHistory()
    {
        using Report report = await Report.FromStringAsync(Template);
        await report.PrepareAsync(); Assert.False(report.IsLoadPrepared);
        using MemoryStream input = Input(Prepared); await report.LoadPreparedAsync(input);
        await report.PrepareAsync(); Assert.True(report.IsLoadPrepared); Assert.True(report.IsPrepared);
        string html = Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Html)).Content);
        Assert.Contains("当前模板", html); Assert.DoesNotContain("历史快照", html);
        await report.PrepareAsync(append: true); Assert.True(report.IsLoadPrepared);
        using CancellationTokenSource cancel = new(); cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.PrepareAsync(cancel.Token));
        Assert.True(report.IsLoadPrepared); Assert.False(report.IsPrepared);
        report.Clear(); Assert.False(report.IsLoadPrepared);
    }

    /// <summary>失败/预取消加载不能改写上次成功加载来源和准备缓存，不论旧来源是哪一种。</summary>
    [Theory]
    [InlineData(false, "prepared")]
    [InlineData(true, "prepared")]
    [InlineData(false, "template")]
    [InlineData(true, "template")]
    [InlineData(false, "cancel")]
    [InlineData(true, "cancel")]
    public async Task RejectedLoadPreservesSource(bool wasPrepared, string fault)
    {
        using Report report = await Report.FromStringAsync(Template); await report.PrepareAsync();
        if (wasPrepared) { using MemoryStream input = Input(Prepared); await report.LoadPreparedAsync(input); }
        var before = report.PreparedPages;
        if (fault == "prepared")
        { using MemoryStream bad = Input("<broken>"); await Assert.ThrowsAsync<InvalidDataException>(() => report.LoadPreparedAsync(bad)); }
        else if (fault == "template")
            await Assert.ThrowsAnyAsync<Exception>(() => report.LoadContentAsync("{broken", "report.json"));
        else
        {
            using CancellationTokenSource cancel = new(); cancel.Cancel(); using MemoryStream input = Input(Prepared);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.LoadPreparedAsync(input, cancel.Token));
        }
        Assert.Equal(wasPrepared, report.IsLoadPrepared); Assert.Same(before, report.PreparedPages);
    }

    /// <summary>释放后读状态必须明确失败，不能把残留布尔当作仍可使用的报表。</summary>
    [Fact]
    public async Task DisposedInstanceRejectsSourceRead()
    {
        Report report = new(); using MemoryStream input = Input(Prepared); await report.LoadPreparedAsync(input);
        report.Dispose(); Assert.Throws<ObjectDisposedException>(() => report.IsLoadPrepared);
    }

    private static MemoryStream Input(string content) => new(Encoding.UTF8.GetBytes(content));
}
