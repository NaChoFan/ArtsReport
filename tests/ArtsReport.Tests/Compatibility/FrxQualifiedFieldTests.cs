using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Compatibility;

/// <summary>验证 FRX 编辑时保留显式表名，宿主读取和设计草稿中转互不干扰。</summary>
public sealed class FrxQualifiedFieldTests
{
    /// <summary>保留根名和可能打断字段语法的字符不能替换旧前缀，也不能在保存中误写为参数或汇总。</summary>
    /// <param name="name">与方括号表达式语法冲突的源内部名。</param>
    /// <returns>检查独立表达式、混排文本和 FRX 回写的任务。</returns>
    [Theory]
    [InlineData("Fields")]
    [InlineData("parameters.Data")]
    [InlineData("TOTALS")]
    [InlineData("a[b]c")]
    [InlineData("a\r\nb")]
    public async Task UnsafeSourceNamesLeaveLegacyReferencesIntact(string name)
    {
        Assert.False(ReportFieldReference.CanQualifySource(name));
        var band = new ReportBand
        {
            DataSourceName = name,
            Components = [new TextObject { Expression = "[Fields.X]" }, new TextObject { Text = "值 [Fields.X]" }],
        };
        var report = new ReportDocument { DataSources = [new() { Name = name }], Pages = [new() { Bands = [band] }] };
        FrxReportTemplateSerializer.QualifyDesignerFields(report);
        var designer = FastReportTemplateServiceFactory.CreateForDesigner();
        foreach (var document in new[] { report, await RoundTripAsync(designer, report, "saved.frx") })
        {
            var components = document.Pages.Single().Bands.Single().Components;
            Assert.Equal("[Fields.X]", Assert.IsType<TextObject>(components[0]).Expression);
            Assert.Equal("值 [Fields.X]", Assert.IsType<TextObject>(components[1]).Text);
        }
    }

    /// <summary>同一模板分别通过宿主和设计器读取。旧模式保留当前行语义，编辑副本显示表名且不得改变原报告。</summary>
    /// <returns>完成独立读取、草稿还原与 FRX 再次读取的异步任务。</returns>
    [Fact]
    public async Task OnlyDesignerAndItsWorkingCopyQualifyCurrentRowFields()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "data-band-fields.frx");
        var host = FastReportTemplateServiceFactory.Create();
        var designer = FastReportTemplateServiceFactory.CreateForDesigner();
        var report = await host.LoadAsync(path);
        var editing = await designer.LoadAsync(path);
        Assert.Equal(["[基本信息.处方编号]", "[Fields.药品名称]", "[Fields.规格]"], TextExpressions(report));
        string[] expected = ["[基本信息.处方编号]", "[处方明细.药品名称]", "[处方明细.规格]"];
        Assert.Equal(expected, TextExpressions(editing));
        var copy = await RoundTripAsync(designer, report, "draft.json");
        Assert.Equal(TextExpressions(report), TextExpressions(copy));
        FrxReportTemplateSerializer.QualifyDesignerFields(copy);
        Assert.Equal(expected, TextExpressions(copy));
        Assert.Equal(expected, TextExpressions(await RoundTripAsync(designer, copy, "saved.frx")));
        Assert.Equal("[Fields.药品名称]", TextExpressions(report)[1]);
    }

    /// <summary>同名跨表字段、关系路径、点号表名和特殊字符均按原文保留，嵌套对象的当前行使用实际所属带。</summary>
    /// <returns>完成设计器读写两次模型的异步任务。</returns>
    [Fact]
    public async Task QualifiedNamesKeepLiteralPathsAndNestedRowOwnership()
    {
        const string template = """
            <Report>
              <Dictionary>
                <TableDataSource Name="库.明细-$1" Alias="显示名"><Column Name="名称"/></TableDataSource>
                <TableDataSource Name="其他"><Column Name="名称"/></TableDataSource>
              </Dictionary>
              <ReportPage Name="P">
                <DataBand Name="D" DataSource="库.明细-$1" Filter="[库.明细-$1.数量] &gt; 0">
                  <Sort><Sort Expression="[Fields.数量]"/></Sort>
                  <TextObject Name="A" Text="[库.明细-$1.上级.名称]"/>
                  <TextObject Name="B" Text="[其他.名称]"/>
                  <TextObject Name="C" Text="[未声明.名称]"/>
                  <ContainerObject Name="Box">
                    <TextObject Name="Inline" Text="内容 {Fields.名称} / {其他.名称}" Brackets="{,}"/>
                  </ContainerObject>
                  <TableObject Name="Grid">
                    <TableColumn Width="120"/>
                    <TableRow Height="30"><TableCell Text="[Fields.规格]"/></TableRow>
                  </TableObject>
                  <ChildBand Name="Child"><TextObject Name="ChildText" Text="[Fields.名称]"/></ChildBand>
                  <DataBand Name="Nested" DataSource="其他"><TextObject Name="NestedText" Text="[Fields.名称]"/></DataBand>
                </DataBand>
              </ReportPage>
            </Report>
            """;
        var designer = FastReportTemplateServiceFactory.CreateForDesigner();
        var report = await designer.LoadFromStringAsync(template, "test.frx");
        foreach (var document in new[] { report, await RoundTripAsync(designer, report, "saved.frx") })
        {
            var band = Assert.Single(document.Pages.Single().Bands, item => item.Name == "D");
            Assert.Equal("[库.明细-$1.数量] > 0", band.FilterExpression);
            Assert.Equal("[库.明细-$1.数量]", Assert.Single(band.Sorts).Expression);
            Assert.Equal(["[库.明细-$1.上级.名称]", "[其他.名称]", "[未声明.名称]", "[库.明细-$1.名称]", "[其他.名称]"],
                TextExpressions(document));
            var container = Assert.Single(band.Components.OfType<ContainerObject>());
            Assert.Equal("内容 {库.明细-$1.名称} / {其他.名称}", Assert.Single(container.Components.OfType<TextObject>()).Text);
            var table = Assert.Single(band.Components.OfType<TableObject>());
            Assert.Equal("[库.明细-$1.规格]", table.Rows.Single().Cells.Single().Expression);
        }
    }

    /// <summary>保护表达式中的字面量和注释，禁用表达式、无绑定数据带、固定带和多源分组不得借用第一张表。</summary>
    /// <returns>完成原生模板打开和重开后的语义对比任务。</returns>
    [Fact]
    public async Task StaticTextAndAmbiguousRowsAreNotRebound()
    {
        const string template = """
            <Report>
              <Dictionary><TableDataSource Name="Rows"/><TableDataSource Name="Other"/></Dictionary>
              <ReportPage Name="P">
                <PageHeaderBand Name="Top"><TextObject Text="[Fields.X]"/></PageHeaderBand>
                <GroupHeaderBand Name="Group" Condition="[Fields.X]">
                  <TextObject Text="[Fields.X]"/>
                  <DataBand Name="Main" DataSource="Rows">
                    <TextObject Name="Formula" Text='[IIf([Fields.X] &gt; 0, "[Fields.X]", [Parameters.P] /* [Fields.Y] */)]'/>
                    <TextObject Name="Static" Text="[Fields.X]" AllowExpressions="false"/>
                  </DataBand>
                  <DataBand Name="Second" DataSource="Other"/>
                </GroupHeaderBand>
                <DataBand Name="Unbound"><TextObject Text="[Fields.X]"/></DataBand>
              </ReportPage>
            </Report>
            """;
        var designer = FastReportTemplateServiceFactory.CreateForDesigner();
        var report = await designer.LoadFromStringAsync(template, "test.frx");
        foreach (var document in new[] { report, await RoundTripAsync(designer, report, "saved.frx") })
        {
            var bands = document.Pages.Single().Bands;
            Assert.Equal("[Fields.X]", bands.Single(band => band.Name == "Group").GroupExpression);
            var texts = bands.Single(band => band.Name == "Main").Components.OfType<TextObject>().ToArray();
            Assert.Equal("[IIf([Rows.X] > 0, \"[Fields.X]\", [Parameters.P] /* [Fields.Y] */)]", texts[0].Expression);
            Assert.Equal("[Fields.X]", texts[1].Text);
            Assert.Null(texts[1].Expression);
            foreach (var band in bands.Where(band => band.Name is "Top" or "Group" or "Unbound"))
                Assert.Equal("[Fields.X]", Assert.Single(band.Components.OfType<TextObject>()).Expression);
        }
    }

    /// <summary>按物理顺序读取第一页面的顶层文本表达式，排除标签和静态标题。</summary>
    /// <param name="report">待检查的单页示例。</param>
    /// <returns>具有实际表达式的顶层文本内容。</returns>
    private static string[] TextExpressions(ReportDocument report) => report.Pages.Single().Bands.SelectMany(band => band.Components)
        .OfType<TextObject>().Select(text => text.Expression).OfType<string>().Where(value => value.Length > 0).ToArray();

    /// <summary>用同一服务执行真实序列化及重新解析，验证中转模型与原报告分离。</summary>
    /// <param name="service">带 FRX 配置的模板服务。</param>
    /// <param name="report">原报告。</param>
    /// <param name="fileName">控制读写格式的文件名，实际内容只保留在内存。</param>
    /// <returns>反序列化得到的独立模型。</returns>
    private static async Task<ReportDocument> RoundTripAsync(ReportTemplateService service, ReportDocument report, string fileName)
    {
        using MemoryStream stream = new();
        await service.SaveAsync(stream, fileName, report);
        stream.Position = 0;
        return await service.LoadAsync(stream, fileName);
    }
}
