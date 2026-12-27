using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Compatibility;

/// <summary>验证明细目标在模板、布局和准备快照中保持惰性数据，且不降级为普通超链接。</summary>
public sealed class FpxDetailNavigationTests
{
    /// <summary>明细页和明细报表分别写回标准 FRX 属性，并在版本八 FPX 中保留目标、参数名和已求值的内容。</summary>
    /// <param name="kind">来自模板的明细类型。</param>
    /// <param name="target">可能包含特殊字符的本地匹配键。</param>
    /// <param name="attribute">应写入 FRX 的目标属性。</param>
    /// <returns>三阶段往返和篡改版本检查完成的任务。</returns>
    [Theory]
    [InlineData(ReportHyperlinkKind.DetailPage, "明细页", "Hyperlink.DetailPageName")]
    [InlineData(ReportHyperlinkKind.DetailReport, "订单&明细.frx", "Hyperlink.DetailReportName")]
    public async Task DetailLinkSurvivesFrxLayoutAndPreparedSnapshot(ReportHyperlinkKind kind, string target, string attribute)
    {
        var template = new ReportDocument
        {
            Pages = [new ReportPage
            {
                Name = "Page1", Bands = [new ReportBand
                {
                    Kind = ReportBandKind.ReportTitle, Name = "Title1", Height = 18,
                    Components = [new TextObject
                    {
                        Name = "Link", Width = 50, Height = 8, Text = "查看",
                        Hyperlink = new() { Kind = kind, DetailTarget = target, DetailParameterName = "Key.Id", Value = "42" },
                    }],
                }],
            }],
        };

        var serializer = new FrxReportTemplateSerializer();
        using var frx = new MemoryStream();
        await serializer.WriteAsync(template, frx, new ReportSaveOptions());
        frx.Position = 0;
        var element = Assert.Single(XDocument.Load(frx).Descendants("TextObject"));
        Assert.Equal(target, (string?)element.Attribute(attribute));
        Assert.Equal("Key.Id", (string?)element.Attribute("Hyperlink.ReportParameter"));
        frx.Position = 0;
        var report = await serializer.ReadAsync(frx, new ReportLoadOptions());
        Assert.Equal(target, report.Pages[0].Bands[0].Components[0].Hyperlink?.DetailTarget);

        var layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        layout.Outlines.Add(new LayoutOutlineNode { PageNumber = 1, Text = "目录" });
        using var fpx = new MemoryStream();
        await new FpxPreparedLayoutWriter().WriteAsync(fpx, layout, "明细");
        fpx.Position = 0;
        var read = await new FpxPreparedLayoutReader().ReadAsync(fpx);
        var xml = read.Source.SourceXml;
        Assert.Equal("8", (string?)xml.Root!.Attribute("ArtsReport.SnapshotVersion"));
        Assert.Equal("目录", Assert.Single(read.Layout.Outlines).Text);
        var link = read.Layout.Pages[0].Bands[0].Components[0];
        Assert.Equal(kind, link.HyperlinkKind);
        Assert.Equal(target, link.DetailTarget);
        Assert.Equal("Key.Id", link.DetailParameterName);
        Assert.Equal("42", link.HyperlinkValue);

        xml.Root.SetAttributeValue("ArtsReport.SnapshotVersion", "7");
        using var downgraded = new MemoryStream();
        xml.Save(downgraded);
        downgraded.Position = 0;
        await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedLayoutReader().ReadAsync(downgraded));
    }
}
