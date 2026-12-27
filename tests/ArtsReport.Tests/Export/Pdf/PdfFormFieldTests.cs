using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ArtsReport.Core;
using ArtsReport.Export.Pdf;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.Pdf;

/// <summary>验证 PDF 表单域、坐标、预填值、页面引用及输入边界。</summary>
public sealed class PdfFormFieldTests
{
    /// <summary>使用双页物理布局，验证签名以外的交互域可以与已有超链接及大纲共存。</summary>
    /// <returns>导出并解析 PDF 的任务。</returns>
    [Fact]
    public async Task FieldsRemainEditableAndKeepInitialAppearanceAndLinks()
    {
        var options = new PdfExportOptions
        {
            FormFields =
            [
                new() { Name = "Order", Bounds = new(25.4, 12.7, 50.8, 12.7), Value = "Invoice (42)", FontSize = 12 },
                new() { Name = "Approved", Kind = PdfFormFieldKind.CheckBox, Bounds = new(25.4, 38.1, 12.7, 12.7), Checked = true },
                new() { Name = "复核人", PageNumber = 2, Bounds = new(20, 20, 110, 12), Value = "中文预填 > /AA (保持纯文本)" },
                new() { Name = "Optional", PageNumber = 2, Kind = PdfFormFieldKind.CheckBox, Bounds = new(20, 40, 10, 10) },
            ],
        };
        byte[] bytes = (await new PdfReportExporter().RenderAsync(Context(options))).Content;
        string pdf = Encoding.Latin1.GetString(bytes);
        Assert.Contains("/AcroForm ", pdf);
        Assert.Contains("/NeedAppearances false", pdf);
        Assert.Contains("/BaseFont /Helvetica", pdf);
        Assert.Contains("/Subtype /Link", pdf);
        Assert.Contains("/Outlines", pdf);
        Assert.Contains("/Rect [72 720 216 756] /F 4 /Ff 0", pdf);
        Assert.Contains("/DA (/Helv 12 Tf 0 g)", pdf);
        Assert.Contains("/V /Yes /DV /Yes /AS /Yes", pdf);
        Assert.Contains("/V /Off /DV /Off /AS /Off", pdf);
        Assert.Contains("/Initial Do", pdf);
        Assert.DoesNotContain("/AA (", pdf);
        Assert.Equal(4, Regex.Matches(pdf, "/Subtype /Widget").Count);
        Assert.Equal(2, Regex.Matches(pdf, "/FT /Tx").Count);
        Assert.Equal(2, Regex.Matches(pdf, "/FT /Btn").Count);
        foreach (var field in options.FormFields)
        {
            string name = Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(field.Name));
            Assert.Contains($"/T <FEFF{name}>", pdf);
            if (field.Kind == PdfFormFieldKind.Text)
            {
                string value = Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(field.Value));
                Assert.Contains($"/V <FEFF{value}> /DV <FEFF{value}>", pdf);
            }
        }
        var widgets = Regex.Matches(pdf, @"(\d+) 0 obj\s*<< /Type /Annot /Subtype /Widget /P (\d+) 0 R");
        Assert.Equal(4, widgets.Count);
        Assert.Equal(widgets[0].Groups[2].Value, widgets[1].Groups[2].Value);
        Assert.NotEqual(widgets[0].Groups[2].Value, widgets[2].Groups[2].Value);
        foreach (Match widget in widgets)
        {
            string id = widget.Groups[1].Value;
            Assert.Matches(@"/Fields \[[^\]]*\b" + id + @" 0 R", pdf);
            Assert.Matches(@"/Annots\s*\[[^\]]*\b" + id + @" 0 R", pdf);
        }
    }

    /// <summary>非法位置、重复名、控件类型和不支持的文档组合均须显式失败。</summary>
    /// <returns>异常路径验证任务。</returns>
    [Fact]
    public async Task InvalidFieldsAndIncompatibleModesAreRejected()
    {
        var renderer = new PdfReportExporter();
        LayoutRectangle bounds = new(5, 5, 50, 10);
        PdfFormField valid = new() { Name = "Order", Bounds = bounds };
        foreach (var options in new PdfExportOptions[]
        {
            new() { FormFields = [valid, valid] },
            new() { FormFields = [new() { Name = "Nested.Name", Bounds = bounds }] },
            new() { FormFields = [new() { Name = "A", Bounds = bounds, PageNumber = 3 }] },
            new() { FormFields = [new() { Name = "A", Bounds = bounds, Value = "a\nb" }] },
            new() { FormFields = [new() { Name = "A", Bounds = bounds, Kind = (PdfFormFieldKind)99 }] },
            new() { FormFields = [new() { Name = "A", Bounds = new(5, 5, 500, 20) }] },
            new() { FormFields = [new() { Name = "A", Bounds = new(5, double.NaN, 50, 20) }] },
            new() { FormFields = [valid], PdfA = true },
            new() { FormFields = [valid], OwnerPassword = "test" },
            new() { FormFields = [valid], Signature = new((_, _) => throw new InvalidOperationException()) },
        })
            await Assert.ThrowsAsync<ReportRenderingException>(() => renderer.RenderAsync(Context(options)));
    }

    /// <summary>表单字段仅由授权的 .NET 宿主声明，服务请求不能借此覆盖页面内容。</summary>
    [Fact]
    public void FieldDefinitionsAreNotAcceptedFromJson()
    {
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var incoming = JsonSerializer.Deserialize<PdfExportOptions>("""{"formFields":[{"name":"Injected"}]}""", json)!;
        Assert.Empty(incoming.FormFields);
        var local = new PdfExportOptions { FormFields = [new() { Name = "Private", Bounds = new(1, 1, 40, 10) }] };
        Assert.DoesNotContain("formFields", JsonSerializer.Serialize(local, json), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>第一页保留已有链接，第二页验证从无注释创建表单的路径。</summary>
    /// <param name="options">本次请求选项。</param>
    /// <returns>使用两种纸张尺寸的渲染上下文。</returns>
    private static RenderContext Context(PdfExportOptions options) => new()
    {
        Format = RenderFormat.Pdf, FormatOptions = options,
        LayoutDocument = new()
        {
            Pages =
            [
                new() { Width = 215.9, Height = 279.4, Bands = [new() { Components =
                    [new() { Bounds = new(5, 80, 30, 10), HyperlinkKind = ReportHyperlinkKind.Url, HyperlinkValue = "https://example.org/" }] }] },
                new() { Width = 210, Height = 297 },
            ],
            Outlines = [new() { Text = "表单", PageNumber = 1 }],
        },
    };
}
