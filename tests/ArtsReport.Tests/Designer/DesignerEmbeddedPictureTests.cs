using System.Net;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer;

/// <summary>用合成的静态色块覆盖设计器读取、保存点、预览及两次 FRX 保存，不访问外部图片。</summary>
public sealed class DesignerEmbeddedPictureTests
{
    /// <summary>栏尾内嵌 PNG 既可单独存在，也可与未填充的图片框共存。经过设计器的 JSON 中间模型仍保留原始编码。</summary>
    /// <param name="withPlaceholder">是否在同一栏尾追加一个空图片框。</param>
    /// <returns>完成打开、预览、模型中转及保存重开的异步任务。</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ColumnFooterPngSurvivesDesignerOpenPreviewAndSave(bool withPlaceholder)
    {
        var template = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "embedded-picture.frx"));
        string png = template.Descendants("PictureObject").Single().Attribute("Image")!.Value;
        if (withPlaceholder)
            template.Descendants("ColumnFooterBand").Single().Add(new XElement("PictureObject",
                new XAttribute("Name", "Empty"), new XAttribute("Left", "113.4"),
                new XAttribute("Width", "37.8"), new XAttribute("Height", "37.8")));

        DesignerState state = new();
        await state.OpenTemplateAsync(template.ToString(), "receipt.frx");
        Assert.Null(state.ErrorMessage);
        Assert.Empty(state.ImportDiagnostics);
        Assert.False(state.HasUnsavedChanges);
        string model = await state.CaptureSavePointAsync();
        string source = "data:image/png;base64," + png;
        Assert.Contains(source, WebUtility.HtmlDecode(await state.PreviewHtmlAsync()));
        Assert.Null(state.ErrorMessage);

        // 桌面设计器传送统一 JSON 模型，浏览器保存时再转回原生模板。
        await state.OpenJsonAsync(model);
        Assert.Null(state.ErrorMessage);
        string saved = await state.SaveTemplateAsync("receipt.frx");
        Assert.Null(state.ErrorMessage);
        // 字符串解析器不消费 UTF-8 字节序标识，实际文件仍按原字节回读。
        var pictures = XDocument.Parse(saved.TrimStart('\uFEFF')).Descendants("PictureObject").ToArray();
        Assert.Equal(withPlaceholder ? 2 : 1, pictures.Length);
        Assert.Equal(png, Assert.Single(pictures, p => p.Attribute("Image") is not null).Attribute("Image")!.Value);
        Assert.All(pictures, p => Assert.Null(p.Attribute("ImageLocation")));
        await state.OpenTemplateAsync(saved, "receipt.frx");
        Assert.Null(state.ErrorMessage);
        var objects = state.Report.Pages.Single().Bands.SelectMany(b => b.Components).OfType<PictureObject>();
        Assert.Equal(source, Assert.Single(objects, image => image.SourceKind == PictureSourceKind.Base64).Source);
        Assert.Equal(saved, await state.SaveTemplateAsync("receipt.frx"));
    }
}
