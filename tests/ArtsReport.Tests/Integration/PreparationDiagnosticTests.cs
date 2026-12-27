using System.Text.Json;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Integration;

/// <summary>真实Prepare错误定位仅保存模板元数据，不改原异常/取消行为或把旧诊断带到新模板。</summary>
public sealed class PreparationDiagnosticTests
{
    private const string Template = """{"pages":[{"bands":[{"kind":"ReportTitle","height":8,"components":[{"$type":"text","name":"BadText","width":70,"height":6,"expression":"1 + * 2"}]}]}]}""";

    /// <summary>已有表达式异常继续传播，额外诊断指出实际组件及稳定索引路径，不猜显式表达式的细分失败阶段。</summary>
    [Fact]
    public async Task ComponentFailureHasStructuralLocation()
    {
        using Report report = await Report.FromStringAsync(Template);
        await Assert.ThrowsAsync<ReportExpressionException>(() => report.PrepareAsync());
        var diagnostic = Assert.IsAssignableFrom<object>(Read(report));
        Assert.Equal("COMPONENT_PREPARATION_FAILED", Property(diagnostic, "Code"));
        Assert.Equal("BadText", Property(diagnostic, "ComponentName"));
        Assert.Equal("/Pages/0/Bands/0/Components/0", Property(diagnostic, "Path"));
        Assert.Null(Property(diagnostic, "Property")); Assert.False(report.IsPrepared);
    }

    /// <summary>真实正文片段观察比组件粗定位先到，保留Text属性与UTF-16起点，不复制表达式正文。</summary>
    [Fact]
    public async Task InlineTextFailureKeepsObservedPropertyAndPosition()
    {
        using Report report = await Report.FromStringAsync(Template); var text = Text(report); text.Expression = null; text.Text = "说明 [1 + * 2]";
        await Assert.ThrowsAsync<ReportExpressionException>(() => report.PrepareAsync()); var diagnostic = Read(report); Assert.NotNull(diagnostic);
        Assert.Equal("Text", Property(diagnostic, "Property")); Assert.Equal(0, Property(diagnostic, "FragmentOrdinal")); Assert.Equal(3, Property(diagnostic, "Character"));
    }

    /// <summary>新增观察不得包装或替换正式求值异常，快照也不保存异常正文/表达式/业务对象。</summary>
    [Fact]
    public async Task OriginalExceptionIdentityAndPrivacyArePreserved()
    {
        using Report report = await Report.FromStringAsync(Template);
        report.RegisterAssembly(typeof(PreparationDiagnosticTests).Assembly); report.AllowScriptExecution = true;
        Text(report).Expression = "global::ArtsReport.Tests.Integration.PreparationDiagnosticTests.Probe.Fail()";
        ReportExpressionException original = new("SYNTHETIC_PRIVATE_ERROR"); Probe.Error = original;
        try
        {
            var actual = await Assert.ThrowsAsync<ReportExpressionException>(() => report.PrepareAsync()); Assert.Same(original, actual);
            var diagnostic = Read(report); Assert.NotNull(diagnostic); string serialized = JsonSerializer.Serialize(diagnostic);
            Assert.DoesNotContain("SYNTHETIC_PRIVATE_ERROR", serialized); Assert.DoesNotContain("Probe.Fail", serialized);
        }
        finally { Probe.Error = null; }
    }

    /// <summary>下一次被接受的准备先清旧诊断；修复后成功不会继续显示上次错误。</summary>
    [Fact]
    public async Task SuccessfulRetryClearsPreviousDiagnostic()
    {
        using Report report = await Report.FromStringAsync(Template); await Assert.ThrowsAsync<ReportExpressionException>(() => report.PrepareAsync());
        var old = Read(report); Assert.NotNull(old);
        Text(report).Expression = "3 + 4"; await report.PrepareAsync(); Assert.Null(Read(report)); Assert.True(report.IsPrepared);
        Assert.Equal("BadText", Property(old, "ComponentName"));
    }

    /// <summary>失败加载保留原上下文诊断，成功模板替换和Clear释放；旧快照不是新模型的跳转授权。</summary>
    [Fact]
    public async Task TemplateLifetimeClearsOnlyOnSuccessfulReplacement()
    {
        using Report report = await Report.FromStringAsync(Template); await Assert.ThrowsAsync<ReportExpressionException>(() => report.PrepareAsync());
        var old = Read(report); Assert.NotNull(old);
        await Assert.ThrowsAnyAsync<Exception>(() => report.LoadFromStringAsync("bad")); Assert.Same(old, Read(report));
        await report.LoadFromStringAsync(Template); Assert.Null(Read(report));
        await Assert.ThrowsAsync<ReportExpressionException>(() => report.PrepareAsync()); Assert.NotNull(Read(report)); report.Clear(); Assert.Null(Read(report));
    }

    /// <summary>数据准备失败和生命周期取消不冒充组件错误；被拒绝的无效调用不抢占已有诊断。</summary>
    [Fact]
    public async Task NonComponentFailuresAndCancellationDoNotInventTargets()
    {
        using Report report = await Report.FromStringAsync(Template); await Assert.ThrowsAsync<ReportExpressionException>(() => report.PrepareAsync());
        var old = Read(report); Assert.NotNull(old);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => report.PrepareAsync(0)); Assert.Same(old, Read(report));
        report.StartReport += (_, _) => report.Abort();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.PrepareAsync()); Assert.Null(Read(report)); Assert.False(report.IsPrepared);
        using Report dataFailure = await Report.FromStringAsync(Template);
        dataFailure.Document.Parameters.Add(new() { Name = "P", DataType = "Int32", DefaultValue = "INVALID_SYNTHETIC" });
        await Assert.ThrowsAsync<FormatException>(() => dataFailure.PrepareAsync()); Assert.Null(Read(dataFailure));
    }

    /// <summary>同名组件只能按实际引用定位，不能把第二个组件故障导航到第一个。</summary>
    [Fact]
    public async Task DuplicateNamesUseActualComponentIndex()
    {
        using Report report = await Report.FromStringAsync(Template);
        report.Document.Pages[0].Bands[0].Components.Insert(0, new TextObject { Name = "BadText", Text = "正常文字", Width = 70, Height = 6 });
        await Assert.ThrowsAsync<ReportExpressionException>(() => report.PrepareAsync());
        var diagnostic = Read(report); Assert.NotNull(diagnostic);
        Assert.Equal("/Pages/0/Bands/0/Components/1", Property(diagnostic, "Path"));
    }

    /// <summary>释放后Report入口沿原契约拒绝，已取到的不可变快照不持有Report或业务对象。</summary>
    [Fact]
    public async Task DisposedReportDoesNotPublishDiagnosticAgain()
    {
        Report report = await Report.FromStringAsync(Template);
        await Assert.ThrowsAsync<ReportExpressionException>(() => report.PrepareAsync()); var snapshot = Read(report); Assert.NotNull(snapshot);
        report.Dispose(); Assert.Throws<ObjectDisposedException>(() => Read(report));
        Assert.Equal("BadText", Property(snapshot, "ComponentName"));
    }

    /// <summary>成功加载准备结果不保留旧Prepare故障，损坏准备流则不抢占原诊断快照。</summary>
    [Fact]
    public async Task PreparedFileReplacementHasSameDiagnosticLifetime()
    {
        using Report report = await Report.FromStringAsync(Template); await Assert.ThrowsAsync<ReportExpressionException>(() => report.PrepareAsync());
        var old = Read(report); Assert.NotNull(old);
        using MemoryStream bad = new(System.Text.Encoding.UTF8.GetBytes("bad"));
        await Assert.ThrowsAsync<InvalidDataException>(() => report.LoadPreparedAsync(bad)); Assert.Same(old, Read(report));
        const string prepared = """<preparedreport><pages><ReportPage><DataBand Height="37.8"><TextObject Width="302.4" Height="30.24" Text="合成准备结果"/></DataBand></ReportPage></pages></preparedreport>""";
        using MemoryStream good = new(System.Text.Encoding.UTF8.GetBytes(prepared));
        await report.LoadPreparedAsync(good); Assert.True(report.IsPrepared); Assert.Null(Read(report));
    }

    /// <summary>表格内部临时Text不能按同名当作根Text定位；通过原源格观察器取得实际Table/Cell细定位。</summary>
    [Fact]
    public async Task TemporaryTableTextDoesNotInventRootTextLocation()
    {
        using Report report = await Report.FromStringAsync(Template);
        var components = report.Document.Pages[0].Bands[0].Components; components.Clear();
        components.Add(new TableObject { Name = "BadTable", Width = 70, Height = 8, Columns = [new() { Width = 70 }],
            Rows = [new() { Height = 8, Cells = [new() { Text = "说明 [1 + * 2]" }] }] });
        await Assert.ThrowsAsync<ReportExpressionException>(() => report.PrepareAsync()); var diagnostic = Read(report); Assert.NotNull(diagnostic);
        Assert.Equal("BadTable", Property(diagnostic, "ComponentName")); Assert.Equal("Rows/0/Cells/0/Text", Property(diagnostic, "Property"));
        Assert.Equal(0, Property(diagnostic, "FragmentOrdinal")); Assert.Equal(3, Property(diagnostic, "Character"));
    }

    private static TextObject Text(Report report) => (TextObject)report.Document.Pages[0].Bands[0].Components[0];
    private static object? Read(Report report) => report.LastPreparationDiagnostic;
    private static object? Property(object? target, string name) => target!.GetType().GetProperty(name)!.GetValue(target);

    /// <summary>仅用于验证现有异常实例传播的可信测试程序集入口，没有设备或外部I/O。</summary>
    public static class Probe
    {
        /// <summary>由当前串行用例提供的原异常，结束后释放。</summary>
        public static ReportExpressionException? Error { get; set; }
        /// <summary>抛出原实例，确认准备失败观察不改异常类型或身份。</summary>
        public static decimal Fail() => throw Error!;
    }
}
