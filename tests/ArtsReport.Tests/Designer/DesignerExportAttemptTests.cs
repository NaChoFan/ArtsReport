using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer;

/// <summary>预览/导出重试必须失效旧结果，准备阶段失败也不能让旧链接冒充本次生成。</summary>
public sealed class DesignerExportAttemptTests
{
    /// <summary>全部入口在忙碌事件前清除本格式旧输出；失败保留编辑且可恢复后重试成功，不跨格式抹掉已有证据。</summary>
    [Theory]
    [InlineData("HTML")] [InlineData("PDF")] [InlineData("XLSX")]
    [InlineData("DOCX")] [InlineData("CSV")] [InlineData("SVG")] [InlineData("PNG")]
    public async Task FailedRetryInvalidatesCachedResultAndCanRecover(string format)
    {
        TogglePreparation measurer = new(); DesignerState state = new(measurer); state.AddText();
        var source = Assert.IsType<TextObject>(state.SelectedComponent); source.Text = "unchanged"; bool dirty = state.HasUnsavedChanges;
        Assert.NotEmpty(await Generate(state, format)); Assert.NotEmpty(Cached(state, format)!);
        string otherFormat = format == "HTML" ? "CSV" : "HTML"; string otherResult = await Generate(state, otherFormat);
        measurer.Fail = true; bool busyObserved = false;
        void Observe()
        {
            if (state.IsBusy && !busyObserved) { busyObserved = true; Assert.True(string.IsNullOrEmpty(Cached(state, format))); }
        }
        state.Changed += Observe;
        Assert.Equal(string.Empty, await Generate(state, format)); state.Changed -= Observe;
        Assert.True(busyObserved); Assert.True(string.IsNullOrEmpty(Cached(state, format))); Assert.False(state.IsBusy);
        Assert.Equal(otherResult, Cached(state, otherFormat));
        Assert.Contains("准备失败", state.ErrorMessage); Assert.Equal(dirty, state.HasUnsavedChanges); Assert.Equal("unchanged", source.Text);
        measurer.Fail = false; Assert.NotEmpty(await Generate(state, format)); Assert.Null(state.ErrorMessage); Assert.False(state.IsBusy);
    }

    private static Task<string> Generate(DesignerState state, string format) => format switch
    {
        "HTML" => state.PreviewHtmlAsync(), "PDF" => state.ExportPdfDataUrlAsync(), "XLSX" => state.ExportXlsxDataUrlAsync(),
        "DOCX" => state.ExportDocxDataUrlAsync(), "CSV" => state.ExportCsvDataUrlAsync(), "SVG" => state.ExportSvgDataUrlAsync(), "PNG" => state.ExportPngDataUrlAsync(),
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };
    private static string? Cached(DesignerState state, string format) => format switch
    {
        "HTML" => state.PreviewHtml, "PDF" => state.PdfDataUrl, "XLSX" => state.XlsxDataUrl,
        "DOCX" => state.DocxDataUrl, "CSV" => state.CsvDataUrl, "SVG" => state.SvgDataUrl, "PNG" => state.PngDataUrl,
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };

    /// <summary>只用于故障注入，测试准备失败后的状态生命周期，不把此宽度估算当真实字体证明。</summary>
    internal sealed class TogglePreparation : IReportTextMeasurer, IReportTextMeasurerPreparation
    {
        internal bool Fail { get; set; }
        /// <inheritdoc/>
        public double MeasureWidth(string text, LayoutComponent style) => text.Length * 2;
        /// <inheritdoc/>
        public Task PrepareAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Fail) throw new ReportLayoutException("准备失败：合成故障");
            return Task.CompletedTask;
        }
    }
}
