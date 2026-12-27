using System.Net;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArtsReport.Tests.Output;

/// <summary>在实际 Razor HTML 中核对画布条码，禁止把动态字段或无效值绘制为误导性的静态图案。</summary>
public sealed class BarcodeCanvasPreviewTests
{
    /// <summary>设计状态从同一编码器取得可扫描的真实模块。关闭说明不影响码图。</summary>
    /// <param name="kind">一维或二维条码。</param>
    /// <param name="value">无需取数的常量。</param>
    /// <returns>Razor 渲染和文件比对任务。</returns>
    [Theory]
    [InlineData(BarcodeKind.QrCode, "二维码")]
    [InlineData(BarcodeKind.DataMatrix, "批次 019")]
    [InlineData(BarcodeKind.UpcE1, "123455")]
    public async Task LiteralUsesPreparedModules(BarcodeKind kind, string value)
    {
        var model = new BarcodeObject { Kind = kind, Value = value, ShowText = false };
        var html = await RenderAsync(model);
        Assert.True(BarcodePngEncoder.TryEncode(ReportPrimitiveContentFactory.CreateBarcode(model, value), out var bytes));
        Assert.Contains("data:image/png;base64," + Convert.ToBase64String(bytes), html);
        Assert.DoesNotContain("<small>", html);
    }

    /// <summary>运行字段不提前求值，编码不合法时在画布上给出诊断。</summary>
    /// <returns>动态和校验失败两种画布元素的渲染任务。</returns>
    [Fact]
    public async Task DynamicOrInvalidContentDoesNotDisplayASampleCode()
    {
        var model = new BarcodeObject { Expression = "[Fields.Code]", Value = "123456", Kind = BarcodeKind.DataMatrix };
        var html = await RenderAsync(model);
        Assert.DoesNotContain("<img", html);
        Assert.Contains("F5", html);
        Assert.Contains("[Fields.Code]", html);
        model.Expression = null;
        model.Kind = BarcodeKind.Itf14;
        html = await RenderAsync(model);
        Assert.DoesNotContain("<img", html);
        Assert.Contains("ITF-14", html);
    }

    private static async Task<string> RenderAsync(BarcodeObject barcode)
    {
        await using var services = new ServiceCollection().AddLogging().AddSingleton(new DesignerState()).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(BarcodeCanvasPreview.Barcode)] = barcode,
            });
            var component = await renderer.RenderComponentAsync<BarcodeCanvasPreview>(parameters);
            return WebUtility.HtmlDecode(component.ToHtmlString());
        });
    }
}
