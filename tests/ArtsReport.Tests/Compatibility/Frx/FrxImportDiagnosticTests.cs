using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Compatibility.Frx;

/// <summary>导入降级必须可见、可定位；严格模式不能返回有损结果。</summary>
public sealed class FrxImportDiagnosticTests
{
    /// <summary>枚举仓库的已支持 FRX 样本；专用负例单独验证预期诊断。</summary>
    public static IEnumerable<object[]> SupportedSamples => Directory.EnumerateFiles(
        Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport"), "*.frx")
        .Where(path => !Path.GetFileName(path).StartsWith("unsupported-", StringComparison.Ordinal)
            || Path.GetFileName(path) == "unsupported-official-highlight.frx") // 历史文件名保留；此完整官方快照已补齐明确的行标题树语义。
        .OrderBy(path => path, StringComparer.Ordinal).Select(path => new object[] { path });

    /// <summary>已有兼容样本必须通过严格导入和写回再读，防止新增诊断掩盖历史对象丢失。</summary>
    [Theory]
    [MemberData(nameof(SupportedSamples))]
    public async Task SupportedSampleRoundTripDoesNotSkipObjects(string path)
    {
        ReportTemplateService service = new([new FrxReportTemplateSerializer()]);
        ReportLoadOptions options = new() { RejectUnsupportedContent = true };
        var report = await service.LoadAsync(path, options);
        Assert.Empty(options.Diagnostics);
        using MemoryStream stream = new();
        await service.SaveAsync(stream, "roundtrip.frx", report);
        stream.Position = 0;
        var restored = await service.LoadAsync(stream, "roundtrip.frx", options);
        Assert.Empty(options.Diagnostics);
        Assert.Equal(report.Pages.Count, restored.Pages.Count);
        Assert.Equal(report.Pages.Sum(page => page.Bands.Count), restored.Pages.Sum(page => page.Bands.Count));
    }

    private const string Source = """
        <Report>
          <ReportPage Name="Page1">
            <DataBand Name="Data1">
              <Sort><Sort Expression="[Orders.Id]" /></Sort>
              <ContainerObject Name="Card">
                <PluginGaugeObject Name="Gauge" Secret="hidden-password" />
              </ContainerObject>
              <PluginBand Name="Fallback" />
            </DataBand>
          </ReportPage>
          <DialogPage Name="Dialog1" />
        </Report>
        """;

    /// <summary>文件级样本通过统一模板服务返回诊断，不依赖设计器单独预扫描。</summary>
    [Fact]
    public async Task SampleFileUsesUnifiedService()
    {
        ReportTemplateService service = new([new FrxReportTemplateSerializer()]);
        ReportLoadOptions options = new();
        await service.LoadAsync(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "unsupported-content-diagnostics.frx"), options);
        Assert.Equal(3, options.Diagnostics.Count);
        Assert.Contains(options.Diagnostics, item => item.Path.Contains("UnsupportedGauge"));
    }

    /// <summary>报告嵌套未知对象、未知带与对话页，不把正常 Sort 误报为丢失。</summary>
    [Fact]
    public async Task ReportsRealMappingLossWithSourceLocation()
    {
        ReportLoadOptions options = new();
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(Source));
        var report = await new FrxReportTemplateSerializer().ReadAsync(stream, options);
        Assert.Single(report.Pages);
        Assert.Equal(3, options.Diagnostics.Count);
        var gauge = Assert.Single(options.Diagnostics, item => item.Path.EndsWith("PluginGaugeObject[Gauge]"));
        Assert.Equal(6, gauge.Line);
        Assert.True(gauge.Column > 0);
        Assert.Contains("ContainerObject[Card]", gauge.Path);
        Assert.DoesNotContain("hidden-password", string.Join(";", options.Diagnostics));
        Assert.Contains(options.Diagnostics, item => item.Code == "FRX_BAND_FALLBACK");
    }

    /// <summary>严格模式保留中文位置错误与诊断，不把兼容错误包装成 XML 无效。</summary>
    [Fact]
    public async Task StrictModeRejectsLoss()
    {
        ReportLoadOptions options = new() { RejectUnsupportedContent = true };
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(Source));
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(stream, options));
        Assert.Contains("FRX_ELEMENT_SKIPPED", error.Message);
        Assert.Contains("第 6 行", error.Message);
        Assert.Single(options.Diagnostics);
    }

    /// <summary>错误根节点不能生成貌似成功的空白报表。</summary>
    [Fact]
    public async Task RejectsWrongRoot()
    {
        using MemoryStream stream = new(Encoding.UTF8.GetBytes("<Other />"));
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(stream, new()));
    }

    /// <summary>诊断随文档撤销恢复，失败打开不清除当前警告，新建清除。</summary>
    [Fact]
    public async Task DesignerKeepsDiagnosticsAcrossEditsAndUndo()
    {
        DesignerState state = new();
        await state.OpenTemplateAsync(Source, "test.frx");
        Assert.Equal(3, state.ImportDiagnostics.Count);
        state.AddText();
        await state.UndoAsync();
        Assert.Equal(3, state.ImportDiagnostics.Count);
        await state.OpenTemplateAsync("<broken", "bad.frx");
        Assert.Equal(3, state.ImportDiagnostics.Count);
        state.NewReport();
        Assert.Empty(state.ImportDiagnostics);
        await state.UndoAsync();
        Assert.Equal(3, state.ImportDiagnostics.Count);
    }
}
