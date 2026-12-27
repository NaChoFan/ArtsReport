using System.Text;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Printing.Core;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Integration;

/// <summary>持续页数上限的三格式/组合/追加与状态测试，设备只能使用显式文件替身。</summary>
public sealed class ReportMaxPagesTests
{
    private const string Template = """
        {"pages":[{"settings":{"width":80,"height":100,"topMargin":4,"bottomMargin":4},"bands":[{"kind":"Data","height":55,"rowCount":5,"components":[{"$type":"text","width":60,"height":8,"text":"合成凭证"}]}]}]}
        """;

    /// <summary>三种模板均保存真正模型字段，重开后仍在分页阶段限制；Clear恢复默认。</summary>
    [Theory]
    [InlineData("json")] [InlineData("xml")] [InlineData("frx")]
    public async Task ThreeFormatsPersistAndApplyMaximum(string format)
    {
        using Report report = await Report.FromStringAsync(Template); report.MaxPages = 2;
        Assert.Equal(2, report.Document.MaxPages);
        string saved = await report.SaveToStringAsync("voucher." + format);
        using Report reopened = await Report.FromStringAsync(saved, "voucher." + format);
        Assert.Equal(2, reopened.MaxPages); Assert.Equal(2, (await reopened.PrepareAsync()).Pages.Count);
        Assert.False(reopened.Aborted);
        reopened.Clear(); Assert.Equal(0, reopened.MaxPages);
    }

    /// <summary>本次限额与持续上限取最小值；本次调用结束不改变模板配置。</summary>
    [Theory]
    [InlineData(2, 4, 2)] [InlineData(4, 2, 2)] [InlineData(0, 3, 3)] [InlineData(10, 20, 5)]
    public async Task PerCallAndPersistentLimitsCompose(int maximum, int requested, int expected)
    {
        using Report report = await Report.FromStringAsync(Template); report.MaxPages = maximum;
        Assert.Equal(expected, (await report.PrepareAsync(requested)).Pages.Count);
        Assert.Equal(maximum, report.MaxPages);
        Assert.Equal(maximum == 0 ? 5 : Math.Min(maximum, 5), (await report.PrepareAsync()).Pages.Count);
    }

    /// <summary>追加预算包含旧物理页，不修改调用方已取得的旧包装。</summary>
    [Fact]
    public async Task AppendUsesRemainingTotalBudget()
    {
        using Report report = await Report.FromStringAsync(Template); report.MaxPages = 3;
        var first = await report.PrepareAsync(1);
        var total = await report.PrepareAsync(true);
        Assert.Equal(3, total.Pages.Count); Assert.Single(first.Pages);
        Assert.Equal(new[] { 1, 2, 3 }, total.Pages.Select(page => page.PageNumber));
        Assert.Equal(1, first.Pages[0].PageNumber); Assert.False(report.Aborted);
    }

    /// <summary>旧页已满或超过新上限时拒绝追加但保留缓存，不能偷偷裁切原单据或启动数据源。</summary>
    [Theory]
    [InlineData(2)] [InlineData(3)]
    public async Task ExhaustedAppendPreservesExistingSnapshot(int maximum)
    {
        using Report report = await Report.FromStringAsync(Template);
        var old = await report.PrepareAsync(3); report.MaxPages = maximum; int starts = 0;
        report.StartReport += (_, _) => starts++;
        await Assert.ThrowsAsync<InvalidOperationException>(() => report.PrepareAsync(true));
        Assert.Same(old, report.PreparedPages); Assert.Equal(0, starts); Assert.False(report.Aborted);
        Assert.Equal(maximum, (await report.PrepareAsync()).Pages.Count);
    }

    /// <summary>零取消持续限制；已冻结旧页不因属性修改而改变，只有下一次准备应用它。</summary>
    [Fact]
    public async Task ChangingMaximumDoesNotCropCachedPages()
    {
        using Report report = await Report.FromStringAsync(Template);
        var old = await report.PrepareAsync(); report.MaxPages = 1;
        string csv = Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Csv)).Content);
        Assert.Equal(5, old.Pages.Count); Assert.Equal(5, csv.Split("合成凭证").Length - 1);
        Assert.Single((await report.PrepareAsync()).Pages);
        report.MaxPages = 0; Assert.Equal(5, (await report.PrepareAsync()).Pages.Count);
    }

    /// <summary>属性设置不能与活动生命周期重入；本次预算不会在开始/结束回调被改写。</summary>
    [Fact]
    public async Task ActivePreparationRejectsPropertyMutation()
    {
        using Report report = await Report.FromStringAsync(Template); report.MaxPages = 2;
        report.StartReport += (_, _) => Assert.Throws<InvalidOperationException>(() => report.MaxPages = 0);
        report.FinishReport += (_, _) => Assert.Throws<InvalidOperationException>(() => report.MaxPages = 0);
        Assert.Equal(2, (await report.PrepareAsync()).Pages.Count); Assert.Equal(2, report.MaxPages);
    }

    /// <summary>预取消失效旧准备结果但不丢配置；下一次仍应用原上限。</summary>
    [Fact]
    public async Task CancelPreservesConfigurationNotPreparedCache()
    {
        using Report report = await Report.FromStringAsync(Template); report.MaxPages = 2; await report.PrepareAsync();
        using CancellationTokenSource canceled = new(); canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.PrepareAsync(canceled.Token));
        Assert.False(report.IsPrepared); Assert.Equal(2, report.MaxPages);
        Assert.Equal(2, (await report.PrepareAsync()).Pages.Count); Assert.False(report.Aborted);
    }

    /// <summary>负值拒绝且不更改既有值；直接模型写入也不能绕过验证。</summary>
    [Fact]
    public async Task InvalidValuesDoNotDisableLimit()
    {
        using Report report = await Report.FromStringAsync(Template); report.MaxPages = 2;
        Assert.Throws<ArgumentOutOfRangeException>(() => report.MaxPages = -1);
        Assert.Throws<ArgumentOutOfRangeException>(() => report.Document.MaxPages = -1);
        Assert.Equal(2, report.MaxPages);
    }

    /// <summary>FRX非法预算不能无声变成无限制，包括小数、负数、溢出和空值。</summary>
    [Theory]
    [InlineData("-1")] [InlineData("1.5")] [InlineData("bad")] [InlineData("2147483648")] [InlineData("")]
    public async Task InvalidFrxBudgetIsExplicit(string value)
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(() => Report.FromStringAsync($"<Report MaxPages=\"{value}\"><ReportPage Name=\"P\" /></Report>", "bad.frx"));
        Assert.Contains("MaxPages", error.ToString());
    }

    /// <summary>不经Integration的布局调用同样应用模型上限，避免Web/设计器绕开它。</summary>
    [Fact]
    public async Task DirectLayoutHonorsModelAndCallBudget()
    {
        using Report report = await Report.FromStringAsync(Template); report.Document.MaxPages = 2;
        Assert.Equal(2, (await new ReportLayoutEngine().LayoutAsync(report.Document, new() { PageLimit = 4 })).Pages.Count);
        Assert.Single((await new ReportLayoutEngine().LayoutAsync(report.Document, new() { PageLimit = 1 })).Pages);
    }

    /// <summary>成功加载以新模板为准；非法加载不改变既有模型与页缓存。</summary>
    [Fact]
    public async Task LoadingResetsOrPreservesMaximumAtomically()
    {
        using Report report = await Report.FromStringAsync(Template); report.MaxPages = 2;
        var old = await report.PrepareAsync();
        await Assert.ThrowsAnyAsync<Exception>(() => report.LoadFromStringAsync("{\"maxPages\":-1}"));
        Assert.Same(old, report.PreparedPages); Assert.Equal(2, report.MaxPages);
        await report.LoadFromStringAsync(Template); Assert.Equal(0, report.MaxPages);
        Assert.Equal(5, (await report.PrepareAsync()).Pages.Count);
    }

    /// <summary>尚未加载的属性可查询/设置；新模板加载采用模板值，释放后的属性不可用。</summary>
    [Fact]
    public async Task UnloadedAndDisposedLifetimeIsExplicit()
    {
        Report report = new(); Assert.Equal(0, report.MaxPages); report.MaxPages = 3;
        Assert.Equal(3, report.MaxPages); await report.LoadFromStringAsync(Template); Assert.Equal(0, report.MaxPages);
        report.Dispose(); Assert.Throws<ObjectDisposedException>(() => report.MaxPages); Assert.Throws<ObjectDisposedException>(() => report.MaxPages = 1);
    }

    /// <summary>普通Render和Print也经过同一预算；后端只检查临时PDF，绝不查设备或提交打印。</summary>
    [Fact]
    public async Task RenderAndPrintUsePersistentBudget()
    {
        FilePrinter printer = new(); using Report report = new(printing: printer);
        await report.LoadFromStringAsync(Template); report.MaxPages = 2;
        await report.RenderAsync(RenderFormat.Html); Assert.Equal(2, report.PreparedPages!.Pages.Count);
        Assert.True((await report.PrintAsync()).Success); Assert.Equal(2, report.PreparedPages!.Pages.Count); Assert.Equal(1, printer.Calls);
    }

    /// <summary>设计器编辑使用已有撤销核心，三个格式保存后模型上限不丢失；不是桌面鼠标验收。</summary>
    [Theory]
    [InlineData("json")] [InlineData("xml")] [InlineData("frx")]
    public async Task DesignerMetadataUndoRedoAndSaveKeepLimit(string format)
    {
        ArtsReport.Designer.WebAssembly.State.DesignerState state = new();
        await state.OpenTemplateAsync(Template, "limit.json");
        state.UpdateReportMetadata(document => document.MaxPages = 2);
        Assert.Equal(2, state.Report.MaxPages);
        await state.UndoAsync(); Assert.Equal(0, state.Report.MaxPages);
        await state.RedoAsync(); Assert.Equal(2, state.Report.MaxPages);
        using Report reopened = await Report.FromStringAsync(await state.SaveTemplateAsync("limit." + format), "limit." + format);
        Assert.Equal(2, reopened.MaxPages); Assert.Equal(2, (await reopened.PrepareAsync()).Pages.Count);
    }

    private sealed class FilePrinter : IPrintService
    {
        internal int Calls;
        public Task<IReadOnlyList<PrinterInfo>> GetPrintersAsync(CancellationToken cancellationToken = default) => throw new InvalidOperationException("测试禁止设备查询。");
        public async Task<PrintResult> PrintAsync(PrintJob job, CancellationToken cancellationToken = default)
        {
            Calls++; byte[] bytes = await File.ReadAllBytesAsync(job.FilePath, cancellationToken);
            Assert.True(bytes.AsSpan().StartsWith("%PDF-"u8)); return new(true, "仅检查文件");
        }
    }
}
