using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Serialization;

/// <summary>验证XML文本节点不会因便捷反序列化或平台换行而改变业务字符串。</summary>
public sealed class XmlTemplateWhitespaceTests
{
    /// <summary>普通文字与两种参数默认值均按原字符往返，且读取器不能关闭宿主输入流。</summary>
    [Theory]
    [InlineData("  ")]
    [InlineData("\t")]
    [InlineData("\r\n\r\n")]
    [InlineData("A\rB\nC\r\nD")]
    public async Task TextAndDefaultValuesPreserveWhitespace(string value)
    {
        ReportDocument report = new()
        {
            Parameters = [new() { Name = "Value", DefaultValue = value }],
            DataSources = [new() { Name = "Rows", Parameters = [new() { Name = "@value", DefaultValue = value }] }],
            Pages = [new() { Bands = [new() { Components = [new TextObject { Name = "Text", Text = value }] }] }]
        };
        XmlReportTemplateSerializer serializer = new();
        using MemoryStream saved = new();
        await serializer.WriteAsync(report, saved, new());
        saved.Position = 0;
        ReportDocument restored = await serializer.ReadAsync(saved, new());
        Assert.True(saved.CanRead);
        Assert.Equal(value, Assert.Single(restored.Parameters).DefaultValue);
        Assert.Equal(value, Assert.Single(Assert.Single(restored.DataSources).Parameters).DefaultValue);
        Assert.Equal(value, Assert.IsType<TextObject>(Assert.Single(Assert.Single(Assert.Single(restored.Pages).Bands).Components)).Text);
    }
}
