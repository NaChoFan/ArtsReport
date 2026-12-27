using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Compatibility.Frx;

/// <summary>原生层级的注册引用保留真实属性链，不用内部Name或显示Alias猜测属性。</summary>
public sealed class FrxBusinessObjectReferenceTests
{
    /// <summary>两级源和复杂包装层中的PropName逐层组合；没有显式根引用时采用根Name。</summary>
    [Theory]
    [InlineData("ReferenceName=\"Clinic.Orders\"", "PropName=\"Lines\"", "Clinic.Orders.Lines")]
    [InlineData("ReferenceName=\"Orders\"", "PropName=\"Lines\"", "Orders.Lines")]
    [InlineData("", "PropName=\"Lines\"", "Header1.Lines")]
    [InlineData("ReferenceName=\"Orders\"", "", "Orders.Detail1")]
    [InlineData("ReferenceName=\"Orders\"", "PropName=\"Lines\" ReferenceName=\"Explicit.Detail\"", "Explicit.Detail")]
    public async Task ChildReferenceUsesPropertyNotAlias(string rootAttributes, string childAttributes, string expected)
    {
        string xml = $"""
            <Report><Dictionary>
              <BusinessObjectDataSource Name="Header1" Alias="表头" {rootAttributes}>
                <BusinessObjectDataSource Name="Detail1" Alias="显示明细" {childAttributes}>
                  <Column Name="Label" DataType="System.String" />
                </BusinessObjectDataSource>
              </BusinessObjectDataSource>
            </Dictionary></Report>
            """;
        ReportLoadOptions options = new();
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml));
        FrxReportTemplateSerializer serializer = new();
        var report = await serializer.ReadAsync(input, options);
        var child = report.DataSources.Single(source => source.Name == "Detail1");
        Assert.Equal(expected, child.ReferenceName); Assert.Equal(expected, child.Source);
        Assert.Equal("显示明细", child.Alias);
        // 元数据路径修正不解除隐式关系/表达式的严格诊断。
        Assert.Contains(options.Diagnostics, diagnostic => diagnostic.Code == "FRX_BUSINESS_OBJECT_HIERARCHY_UNSUPPORTED");
        using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new());
        output.Position = 0;
        var restored = await serializer.ReadAsync(output, new());
        Assert.Equal(expected, restored.DataSources.Single(source => source.Name == "Detail1").ReferenceName);
    }

    /// <summary>根、包装属性、子集合和孙集合均使用真实成员路径，包装对象不是额外数据源。</summary>
    [Fact]
    public async Task ComplexWrapperAndGrandchildMatchTypedGraphPaths()
    {
        const string xml = """
            <Report><Dictionary><BusinessObjectDataSource Name="Header1" ReferenceName="Orders">
              <Column Name="VisibleCare" PropName="Care">
                <BusinessObjectDataSource Name="Detail1" Alias="明细" PropName="Lines">
                  <Column Name="Label" DataType="System.String" />
                  <BusinessObjectDataSource Name="Sub1" Alias="子项" PropName="Items">
                    <Column Name="Value" DataType="System.String" />
                  </BusinessObjectDataSource>
                </BusinessObjectDataSource>
              </Column>
            </BusinessObjectDataSource></Dictionary></Report>
            """;
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml));
        ReportLoadOptions options = new();
        var model = await new FrxReportTemplateSerializer().ReadAsync(input, options);
        Assert.Equal(3, model.DataSources.Count);
        Assert.Equal("Orders.Care.Lines", model.DataSources.Single(source => source.Name == "Detail1").ReferenceName);
        Assert.Equal("Orders.Care.Lines.Items", model.DataSources.Single(source => source.Name == "Sub1").ReferenceName);
        var graph = ObjectDataGraph.Create(Array.Empty<Header>(), "Orders", maximumDepth: 4);
        var references = graph.CreateDataSources().Select(source => source.ReferenceName).Order().ToArray();
        Assert.Equal(references, model.DataSources.Select(source => source.ReferenceName).Order().ToArray());
        Assert.NotEmpty(options.Diagnostics);
    }

    /// <summary>人工原生负例保留到仓库；修正引用后可对接实际Data图身份，但原生表达式仍不得严格导入。</summary>
    [Fact]
    public async Task SampleReferencesBindActualRowsWithoutNaturalKeys()
    {
        string sample = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "unsupported-native-business-hierarchy.frx");
        ReportTemplateService templates = new([new FrxReportTemplateSerializer()]);
        ReportLoadOptions options = new();
        var model = await templates.LoadAsync(sample, options);
        Assert.Equal("Orders.Lines", model.DataSources.Single(source => source.Name == "Detail1").ReferenceName);
        Assert.Single(options.Diagnostics);
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => templates.LoadAsync(sample, new() { RejectUnsupportedContent = true }));

        // 这里只核对元数据到Data的真实身份关联，不修改表达式，不冒充运行时FRX转换已经通过。
        Voucher[] rows = [new() { Name = "甲单", Lines = [new() { Label = "甲明细" }] }, new() { Name = "乙单", Lines = [new() { Label = "乙明细" }] }];
        var graph = ObjectDataGraph.Create(rows, "Orders", maximumDepth: 2).WithDataSourceNames(
            model.DataSources.ToDictionary(source => source.ReferenceName!, source => source.Name));
        foreach (var definition in graph.CreateDataSources())
        {
            var target = model.DataSources.Single(source => source.Name == definition.Name);
            foreach (var field in definition.Fields.Where(field => !target.Fields.Any(existing => existing.Name == field.Name)))
                target.Fields.Add(field);
        }
        model.DataRelations = graph.CreateRelations().ToList();
        ReportDataResolveOptions resolve = new();
        foreach (var source in model.DataSources) resolve.ObjectSources[source.Name] = graph;
        var context = await new ReportDataService().ResolveAsync(model, resolve);
        var parents = context.Tables.Single(table => table.Name == "Header1").Rows;
        var children = context.Tables.Single(table => table.Name == "Detail1").Rows;
        Assert.Equal(2, parents.Count); Assert.Equal(2, children.Count);
        Assert.NotEqual(parents[0].Get(ObjectDataGraph.RowIdentityField), parents[1].Get(ObjectDataGraph.RowIdentityField));
        for (int index = 0; index < 2; index++)
            Assert.Equal(parents[index].Get(ObjectDataGraph.RowIdentityField), children[index].Get(ObjectDataGraph.ParentIdentityField));
        Assert.Equal("甲明细", children[0].Get("Label")); Assert.Equal("乙明细", children[1].Get("Label"));
    }

    /// <summary>没有自然键的合成挂号表头。</summary>
    public sealed class Voucher
    {
        /// <summary>合成单据名称。</summary>
        public string Name { get; init; } = "";
        /// <summary>实际明细集合。</summary>
        public VoucherLine[] Lines { get; init; } = [];
    }

    /// <summary>没有自然外键的合成明细。</summary>
    public sealed class VoucherLine
    {
        /// <summary>可区分所属单据的合成说明。</summary>
        public string Label { get; init; } = "";
    }

    /// <summary>公开具体DTO仅用于零行类型发现，不执行任何getter。</summary>
    public sealed class Header
    {
        /// <summary>复杂包装属性；发现阶段不得读取。</summary>
        public Care Care => throw new InvalidOperationException("不应读取");
    }

    /// <summary>包装层不产生独立业务行。</summary>
    public sealed class Care
    {
        /// <summary>业务子集合；发现阶段不得读取。</summary>
        public Line[] Lines => throw new InvalidOperationException("不应读取");
    }

    /// <summary>子行业务类型。</summary>
    public sealed class Line
    {
        /// <summary>孙集合；发现阶段不得读取。</summary>
        public Item[] Items => throw new InvalidOperationException("不应读取");
    }

    /// <summary>孙行业务类型。</summary>
    public sealed class Item
    {
        /// <summary>值字段；发现阶段不得读取。</summary>
        public string Value => throw new InvalidOperationException("不应读取");
    }
}
