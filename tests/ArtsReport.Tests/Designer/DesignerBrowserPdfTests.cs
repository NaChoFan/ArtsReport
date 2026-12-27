using System.Text;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;
using Microsoft.JSInterop;

namespace ArtsReport.Tests.Designer;

/// <summary>验证浏览器专用 PDF 通过画布绘制，签名域独立于图像，失败后清除历史下载。</summary>
public sealed class DesignerBrowserPdfTests
{
    /// <summary>浏览器宿主需经过本地画布，独立可签名位置不能进入画布，也不能被普通预览筛除后丢失。</summary>
    [Fact]
    public async Task BrowserUsesCanvasForPaperAndRetainsUnsignedWidgets()
    {
        var runtime = new CanvasRuntime();
        var state = new DesignerState(runtime, runtime);
        string file = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "signature-fields.frx");
        await state.OpenTemplateAsync(await File.ReadAllTextAsync(file), "signature-fields.frx");
        string url = await state.ExportPdfDataUrlAsync();
        Assert.StartsWith("data:application/pdf;base64,", url);
        string pdf = Encoding.Latin1.GetString(Convert.FromBase64String(url.Split(',')[1]));
        Assert.Contains("/Subtype /Image", pdf);
        Assert.Equal(3, pdf.Split("/FT /Sig").Length);
        Assert.DoesNotContain("/ByteRange", pdf);
        Assert.Equal(1, runtime.Attempts);
        runtime.Fail = true;
        Assert.Empty(await state.ExportPdfDataUrlAsync());
        Assert.True(string.IsNullOrEmpty(state.PdfDataUrl));
        Assert.False(state.IsBusy);
        Assert.Contains("浏览器绘制失败", state.ErrorMessage);
        Assert.Equal(2, runtime.Attempts);
    }

    /// <summary>仅在调用浏览器纸面绘制时提供可预测的白底数据，不依赖测试机图形库。</summary>
    private sealed class CanvasRuntime : IJSRuntime, IReportTextMeasurer
    {
        internal bool Fail { get; set; }
        internal int Attempts { get; private set; }

        /// <inheritdoc />
        public double MeasureWidth(string text, LayoutComponent style) => text.Length * 2;

        /// <inheritdoc />
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => InvokeAsync<TValue>(identifier, default, args);

        /// <inheritdoc />
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.Equal("artsReportRaster.export", identifier);
            Assert.NotNull(args);
            Assert.DoesNotContain("SupplierApproval", Assert.IsType<string>(args[0]));
            Assert.Equal("rgba", args[1]);
            Attempts++;
            if (Fail) throw new JSException("页面绘制不可用");
            int width = Assert.IsType<int>(args[2]);
            int height = Assert.IsType<int>(args[3]);
            byte[] pixels = new byte[checked(width * height * 4)];
            Array.Fill(pixels, byte.MaxValue);
            return ValueTask.FromResult((TValue)(object)pixels);
        }
    }
}
