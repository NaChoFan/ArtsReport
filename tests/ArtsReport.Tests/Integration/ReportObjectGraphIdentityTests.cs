using ArtsReport.Core;
using ArtsReport.Data;

namespace ArtsReport.Tests.Integration;

/// <summary>共享对象图身份契约不能改变已交付模板的名称、字段或父子端点。</summary>
public sealed class ReportObjectGraphIdentityTests
{
    /// <summary>共享源名算法保持旧根/子集合编码，用于迁移带空格的原生名称。</summary>
    [Theory]
    [InlineData("A", true, "A")]
    [InlineData("A.L", false, "__ArtsReportSource_412E4C")]
    [InlineData("A.L", true, "__ArtsReportSource_412E4C")]
    [InlineData("单", true, "__ArtsReportSource_E58D95")]
    public void SourceEncodingKeepsExistingNames(string reference, bool isRoot, string expected)
        => Assert.Equal(expected, ReportObjectGraphIdentity.GetDataSourceName(reference, isRoot));
    /// <summary>既有UTF8大写十六进制编码原样保留，不因提取共享契约而失配旧关系。</summary>
    [Theory]
    [InlineData("A.L", "__ArtsReportRelation_412E4C")]
    [InlineData("a.L", "__ArtsReportRelation_612E4C")]
    [InlineData("单.行", "__ArtsReportRelation_E58D952EE8A18C")]
    public void StableReferenceKeepsExistingEncoding(string path, string expected)
        => Assert.Equal(expected, ReportObjectGraphIdentity.GetRelationReferenceName(path));

    /// <summary>生成器与Data实际图返回相同契约；改名只影响端点，每次返回独立模型。</summary>
    [Fact]
    public void ActualGraphUsesSharedRelationContract()
    {
        var graph = ObjectDataGraph.Create(Array.Empty<Root>(), "A", maximumDepth: 2);
        var actual = Assert.Single(graph.CreateRelations());
        var expected = ReportObjectGraphIdentity.CreateRelation("A", graph.GetDataSourceName("A.L"), "A.L");
        Assert.Equal(expected.Name, actual.Name); Assert.Equal(expected.ReferenceName, actual.ReferenceName);
        Assert.Equal(expected.ParentDataSourceName, actual.ParentDataSourceName);
        Assert.Equal(expected.ChildDataSourceName, actual.ChildDataSourceName);
        Assert.Equal(expected.ParentColumns, actual.ParentColumns); Assert.Equal(expected.ChildColumns, actual.ChildColumns);
        Assert.Equal(ObjectDataGraph.RowIdentityField, expected.ParentColumns);
        Assert.Equal(ObjectDataGraph.ParentIdentityField, expected.ChildColumns);
        actual.Name = "改名关系";
        Assert.Equal(expected.Name, Assert.Single(graph.CreateRelations()).Name);
        var renamed = ReportObjectGraphIdentity.CreateRelation("中文表头", "中文明细", "A.L");
        Assert.Equal(expected.ReferenceName, renamed.ReferenceName); Assert.True(renamed.Enabled);
    }

    /// <summary>空路径必须前置失败，不能生成可与未知业务源混用的保留关系。</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void InvalidReferencesAreRejected(string? path)
        => Assert.ThrowsAny<ArgumentException>(() => ReportObjectGraphIdentity.CreateRelation("A", "L", path!));

    /// <summary>关系端点为实际内部名称，空端点不得进入模型。</summary>
    [Theory]
    [InlineData("", "L")]
    [InlineData("A", " ")]
    public void InvalidEndpointsAreRejected(string parent, string child)
        => Assert.ThrowsAny<ArgumentException>(() => ReportObjectGraphIdentity.CreateRelation(parent, child, "A.L"));

    /// <summary>零行具体根类型。</summary>
    public sealed class Root
    {
        /// <summary>子集合在类型发现时不读取。</summary>
        public Child[] L => throw new InvalidOperationException("不应读取");
    }

    /// <summary>零行具体明细类型。</summary>
    public sealed class Child
    {
        /// <summary>业务字段在类型发现时不读取。</summary>
        public int Value => throw new InvalidOperationException("不应读取");
    }
}
