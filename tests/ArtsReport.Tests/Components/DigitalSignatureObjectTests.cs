using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Export.Pdf;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Layout.Output;
using ArtsReport.Rendering;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Components;

/// <summary>模板中的待签名框经准备和冻结后仅参与 PDF 字段收集，不产生可见占位图形。</summary>
public sealed class DigitalSignatureObjectTests
{
    private static readonly string Sample = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "signature-fields.frx");

    /// <summary>三类模板在顶层和容器内均保留实际签名框的类型与名称。</summary>
    /// <param name="filename">目标模板名。</param>
    [Theory]
    [InlineData("signature.frx")]
    [InlineData("signature.artsreport.xml")]
    [InlineData("signature.artsreport.json")]
    public async Task SignatureObjectsSurviveTemplateRoundTrip(string filename)
    {
        ReportTemplateService service = new([new FrxReportTemplateSerializer(), new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer()]);
        using FileStream source = File.OpenRead(Sample);
        ReportDocument model = await service.LoadAsync(source, Sample);
        using MemoryStream output = new();
        await service.SaveAsync(output, filename, model);
        output.Position = 0;
        ReportDocument saved = await service.LoadAsync(output, filename);
        var objects = saved.Pages[0].Bands[0].Components;
        Assert.Equal("SupplierApproval", Assert.Single(objects.OfType<DigitalSignatureObject>()).Name);
        var child = Assert.Single(Assert.Single(objects.OfType<ContainerObject>()).Components.OfType<DigitalSignatureObject>());
        Assert.Equal("Acceptance", child.Name);
        Assert.Equal(60, child.Width, 4);
        Assert.Equal(10, child.Top, 4);
    }

    /// <summary>一次准备，普通输出隐藏签名框。专用 PDF 导出与 FPX 重放都生成两个未签名的控件。</summary>
    [Fact]
    public async Task OnlyPdfCollectsTheFieldsAndPreparedReplayKeepsThem()
    {
        using Report report = new();
        await report.LoadAsync(Sample);
        await report.PrepareAsync();
        using MemoryStream input = new();
        await report.SavePreparedAsync(input);
        input.Position = 0;
        using Report reopened = new();
        await reopened.LoadPreparedAsync(input);
        foreach (var document in new[] { report.PreparedPages!, reopened.PreparedPages! })
        {
            var original = document.Pages[0].Bands[0].Components;
            var field = Assert.Single(original, c => c.ComponentKind == nameof(DigitalSignatureObject));
            Assert.Null(field.Content);
            foreach (RenderPurpose purpose in Enum.GetValues<RenderPurpose>())
            {
                var items = document.ForOutput(purpose).Pages[0].Bands[0].Components;
                Assert.DoesNotContain(items, c => c.ComponentKind == nameof(DigitalSignatureObject));
                var container = Assert.Single(items.Select(c => c.Content).OfType<ContainerLayoutContent>());
                Assert.DoesNotContain(container.Components, c => c.ComponentKind == nameof(DigitalSignatureObject));
            }
            var html = await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = document, Purpose = RenderPurpose.Preview });
            Assert.DoesNotContain("SupplierApproval", Encoding.UTF8.GetString(html.Content));
            var pdf = await new PdfReportExporter().RenderAsync(new() { LayoutDocument = document, Format = RenderFormat.Pdf });
            string data = Encoding.Latin1.GetString(pdf.Content);
            Assert.Equal(3, data.Split("/FT /Sig").Length);
            Assert.Contains("/SigFlags 1", data);
            Assert.DoesNotContain("/ByteRange", data);
            Assert.Contains(field, original);
        }
    }

    /// <summary>设计器可直接插入并撤销签名域，初始值没有证书或签署信息。</summary>
    [Fact]
    public async Task DesignerCreatesAnUndoableField()
    {
        DesignerState state = new();
        state.AddDigitalSignature();
        var field = Assert.IsType<DigitalSignatureObject>(state.SelectedComponent);
        Assert.Equal(50, field.Width);
        Assert.Equal(15, field.Height);
        await state.UndoAsync();
        Assert.DoesNotContain(state.Report.Pages[0].Bands.SelectMany(b => b.Components), c => c is DigitalSignatureObject);
    }
}
