using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Integration;

namespace ArtsReport.Tests.Integration;

/// <summary>校验 JSON 发现、运行绑定与授权给设计器的临时记录相互独立。</summary>
public sealed class JsonDesignerBindingTests
{
    private const string Empty = """{"pages":[{"name":"Page1"}]}""";

    /// <summary>空白稿一次注册即可拖列，实际记录不会因发现架构而发送给设计人员。</summary>
    [Fact]
    public async Task SchemaAndExplicitSampleAreSeparated()
    {
        using var report = await Report.FromStringAsync(Empty);
        report.RegisterJsonData("Items", """[{"Name":"业务记录","Amount":null},{"Amount":2.3,"InStock":true}]""", discoverFields: true);
        var source = Assert.Single(report.Document.DataSources);
        Assert.True(source.Enabled);
        Assert.Equal(["String", "Decimal", "Boolean"], source.Fields.Select(field => field.DataType));
        var initial = await report.GetDesignerInputAsync(default);
        Assert.Null(initial.PreviewDataContent);
        Assert.DoesNotContain("业务记录", initial.TemplateContent);
        await report.SetDesignerSampleAsync("Items", """[{"Name":"SampleOnly","Amount":9}]""");
        var sample = await report.GetDesignerInputAsync(default);
        Assert.Contains("SampleOnly", sample.PreviewDataContent);
        Assert.DoesNotContain("SampleOnly", sample.TemplateContent);
        Assert.DoesNotContain("业务记录", sample.PreviewDataContent);
        await Assert.ThrowsAsync<ReportDataSourceException>(() => report.SetDesignerSampleAsync("Items", "[] , \"other\":[]"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => report.GetDesignerInputAsync(default));
    }

    /// <summary>已有 JSON 源按查询路径识别列，保留禁用和显式类型。失败的输入不部分添加列。</summary>
    [Fact]
    public async Task DiscoveryRespectsExistingMetadataAndRejectsAmbiguity()
    {
        using var report = await Report.FromStringAsync(Empty);
        var source = report.RegisterDataSchema("Items", [new ReportDataField { Name = "Amount", DataType = "Int32" }]);
        source.Kind = ReportDataSourceKind.Json;
        source.Query = "rows";
        report.RegisterJsonData("Items", """{"rows":[{"Amount":3,"Label":"Book","Child":{"Name":"A"}}]}""", true);
        Assert.False(source.Enabled);
        Assert.Equal("Int32", source.Fields[0].DataType);
        Assert.Equal("Label", source.Fields[1].Name);
        Assert.Throws<ReportDataSourceException>(() => report.RegisterJsonData("Items", """{"rows":[{"Qty":1,"qty":2}]}""", true));
        Assert.Equal(2, source.Fields.Count);
        report.RegisterJsonData("Other", "[]");
        Assert.Single(report.Document.DataSources);
    }
}
