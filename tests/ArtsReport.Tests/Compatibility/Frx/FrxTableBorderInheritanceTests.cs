using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;

namespace ArtsReport.Tests.Compatibility.Frx;

/// <summary>验证无组件外框时FRX仍保留表格类对象的边框继承元数据。</summary>
public sealed class FrxTableBorderInheritanceTests
{
    /// <summary>颜色和线宽不仅控制组件外框，还供单元格继承；Table与Matrix保存时均不能丢失。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task BorderlessTableLikeObjectsKeepInheritedColorAndWidth(bool matrix)
    {
        ReportComponent component = matrix ? new MatrixObject() : new TableObject();
        component.Name = "InheritedBorder";
        component.Width = 100;
        component.Height = 20;
        component.BorderLines = ReportBorderLines.None;
        component.BorderColor = "#0000FF";
        component.BorderWidth = 1.5;
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.ReportTitle, Height = 20, Components = [component] }] }] };
        FrxReportTemplateSerializer serializer = new();
        using MemoryStream stream = new();
        await serializer.WriteAsync(report, stream, new());
        stream.Position = 0;
        XElement element = Assert.Single(XDocument.Load(stream).Descendants().Where(item => (string?)item.Attribute("Name") == "InheritedBorder"));
        Assert.Equal("None", (string?)element.Attribute("Border.Lines"));
        Assert.Equal("#0000FF", (string?)element.Attribute("Border.Color"));
        Assert.Equal("1.5", (string?)element.Attribute("Border.Width"));
        stream.Position = 0;
        var restored = await serializer.ReadAsync(stream, new());
        var actual = Assert.Single(Assert.Single(Assert.Single(restored.Pages).Bands).Components);
        Assert.Equal(component.GetType(), actual.GetType());
        Assert.Equal(ReportBorderLines.None, actual.BorderLines);
        Assert.Equal(component.BorderColor, actual.BorderColor);
        Assert.Equal(component.BorderWidth, actual.BorderWidth);
    }
}
