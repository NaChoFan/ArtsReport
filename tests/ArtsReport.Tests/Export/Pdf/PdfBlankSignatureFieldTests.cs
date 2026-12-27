using System.Text;
using System.Text.RegularExpressions;
using ArtsReport.Core;
using ArtsReport.Export.Pdf;
using ArtsReport.Layout;
using ArtsReport.Layout.Output;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.Pdf;

/// <summary>检查空白签名域的页面、物理位置、唯一名称和授权筛选，区分可签字段与已签署 PDF。</summary>
public sealed class PdfBlankSignatureFieldTests
{
    /// <summary>合并宿主域和多页模板占位，验证嵌套偏移、同名冲突、原始对象和共享选项不变。</summary>
    /// <returns>实际导出及表单字段检查任务。</returns>
    [Fact]
    public async Task CollectsNestedPageFieldsWithoutMutatingSharedOptions()
    {
        var shared = new PdfExportOptions
        {
            FormFields = [new PdfFormField { Name = "Sign", Bounds = new(10, 80, 30, 10), Value = "Host" }],
        };
        var source = shared.FormFields;
        var exporter = new PdfReportExporter { Options = shared };
        var layout = Layout();
        byte[] bytes = (await exporter.RenderAsync(new() { LayoutDocument = layout })).Content;
        string pdf = Encoding.Latin1.GetString(bytes);
        Assert.Contains("/SigFlags 1", pdf);
        Assert.DoesNotContain("/ByteRange", pdf);
        Assert.DoesNotContain("/adbe.pkcs7.detached", pdf);
        Assert.Contains("/FT /Tx", pdf);
        var widgets = Regex.Matches(pdf, @"(?m)^(\d+) 0 obj\n<< /Type /Annot /Subtype /Widget /P (\d+) 0 R ([^\r\n]+) /FT /Sig ([^\r\n]+)");
        Assert.Equal(3, widgets.Count);
        Assert.Contains("/Rect [72 720 216 756]", widgets[0].Value);
        Assert.Equal(widgets[0].Groups[2].Value, widgets[1].Groups[2].Value);
        Assert.NotEqual(widgets[0].Groups[2].Value, widgets[2].Groups[2].Value);
        string[] expected = ["Sign_2", "Sign_3", "复核_签名"];
        for (int i = 0; i < widgets.Count; i++)
        {
            string fieldName = "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(expected[i])) + ">";
            Assert.Contains("/T " + fieldName, widgets[i].Value);
            Assert.DoesNotContain("/V ", widgets[i].Value);
            Assert.DoesNotContain("/DV ", widgets[i].Value);
            Assert.Contains("/AP << /N ", widgets[i].Value);
            string id = widgets[i].Groups[1].Value;
            Assert.Matches(@"/Fields \[[^\]]*\b" + id + @" 0 R", pdf);
            Assert.Matches(@"/Annots\s*\[[^\]]*\b" + id + @" 0 R", pdf);
        }
        Assert.Same(source, shared.FormFields);
        Assert.Single(shared.FormFields);
        Assert.Equal(4, layout.Pages[0].Bands[0].Components.Count);
        var second = await exporter.RenderAsync(new() { LayoutDocument = new() { Pages = [new() { Width = 210, Height = 297 }] } });
        Assert.DoesNotContain("/FT /Sig", Encoding.Latin1.GetString(second.Content));
    }

    /// <summary>预览和打印不得保留模板签名域，也不得把占位对象栅格化。</summary>
    /// <param name="purpose">非导出用途。</param>
    /// <returns>验证用途过滤的任务。</returns>
    [Theory]
    [InlineData(RenderPurpose.Preview)]
    [InlineData(RenderPurpose.Print)]
    public async Task PlaceholderIsAbsentFromOtherPurposes(RenderPurpose purpose)
    {
        var output = await new PdfReportExporter().RenderAsync(new() { Purpose = purpose, LayoutDocument = Layout() });
        string pdf = Encoding.Latin1.GetString(output.Content);
        Assert.DoesNotContain("/AcroForm", pdf);
        Assert.DoesNotContain("/FT /Sig", pdf);
    }

    /// <summary>空白签名域不能带伪造签名值，自动生成的域遵循已签署文档与归档加密互斥规则。</summary>
    /// <returns>非法组合验证任务。</returns>
    [Fact]
    public async Task RejectsPretendValuesAndIncompatibleModes()
    {
        var exporter = new PdfReportExporter();
        foreach (var options in new PdfExportOptions[]
        {
            new() { UserPassword = "test" },
            new() { PdfA = true },
            new() { Signature = new((_, _) => throw new InvalidOperationException("不应调用签名器")) },
            new() { FormFields = [new() { Kind = PdfFormFieldKind.Signature, Name = "Fake", Bounds = new(1, 2, 40, 10), Value = "pretend" }] },
        })
            await Assert.ThrowsAsync<ReportRenderingException>(() => exporter.RenderAsync(new() { LayoutDocument = Layout(), FormatOptions = options }));
    }

    /// <summary>创建两种纸张、嵌套容器与子报表、重复字段名以及整支隐藏和单独禁用导出的占位。</summary>
    /// <returns>准备好的布局文档。</returns>
    private static ReportLayoutDocument Layout()
    {
        var nested = new LayoutComponent
        {
            Bounds = new(12.7, 6.35, 90, 40),
            Content = new ContainerLayoutContent
            {
                Components = [new()
                {
                    Bounds = new(6.35, 3.175, 70, 30),
                    Content = new SubreportLayoutContent { ExpandedComponents = [Placeholder("Sign", new(6.35, 3.175, 50.8, 12.7))] },
                }],
            },
        };
        var excluded = Placeholder("Excluded", new(5, 135, 30, 8));
        excluded.Exportable = false;
        return new()
        {
            Pages =
            [
                new() { Width = 215.9, Height = 279.4, Bands = [new() { Components =
                [
                    nested, Placeholder("Sign", new(25.4, 40, 50, 12)), excluded,
                    new() { IsVisible = false, Content = new ContainerLayoutContent { Components = [Placeholder("Hidden", new(5, 5, 30, 8))] } },
                ] }] },
                new() { Width = 210, Height = 297, Bands = [new() { Components = [Placeholder("复核.签名", new(25, 25, 40, 10))] }] },
            ],
        };
    }

    /// <summary>构造仅有位置、外观和名称的待签名占位。</summary>
    /// <param name="name">字段名称。</param>
    /// <param name="bounds">相对所在层的矩形。</param>
    /// <returns>没有签名值的布局对象。</returns>
    private static LayoutComponent Placeholder(string name, LayoutRectangle bounds) => new()
    {
        SourceName = name, ComponentKind = nameof(DigitalSignatureObject), Bounds = bounds, Background = "#FF0000",
    };
}
