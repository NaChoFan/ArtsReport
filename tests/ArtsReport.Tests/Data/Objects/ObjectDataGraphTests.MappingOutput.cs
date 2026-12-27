using System.Text;
using ArtsReport.Application;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Scripting;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Data.Objects;

public sealed partial class ObjectDataGraphTests
{
    /// <summary>复用中文已有源名和关系显示名，三格式及源顺序变化后仍正确读取，不执行原SQL，不改模型名称或别名。</summary>
    [Theory]
    [InlineData("json", false)]
    [InlineData("json", true)]
    [InlineData("xml", false)]
    [InlineData("xml", true)]
    [InlineData("frx", false)]
    [InlineData("frx", true)]
    public async Task MappedExistingNamesReachExportsWithoutExecutingTemplateSql(string format, bool reverse)
    {
        Probe<Line> lines = new([new() { Price = 7.25m }]); Probe<Parent> rows = new([new() { Name = "映射主单", Lines = lines }]);
        var original = ObjectDataGraph.Create(rows, "Clinic.Orders");
        var mapped = original.WithDataSourceNames(new Dictionary<string, string> { ["Clinic.Orders"] = "原有主表", ["Clinic.Orders.Lines"] = "原有明细" });
        var (model, options) = Bind(mapped, "Clinic.Orders", "Clinic.Orders.Lines");
        var parentSource = model.DataSources.Single(source => source.ReferenceName == "Clinic.Orders");
        parentSource.Kind = ReportDataSourceKind.Sql; parentSource.Query = "must-not-run"; parentSource.Alias = "原有主表标题";
        parentSource.Fields.Single(field => field.Name == "Name").DisplayName = "原有姓名列标题";
        var edge = model.DataRelations.Single(relation => relation.ChildDataSourceName == "原有明细"); edge.Name = "原有关联显示名";
        model.Pages = [new() { Bands = [
            new() { Name = "Master", DataSourceName = "原有主表", Height = 8, Components = [new TextObject { Name = "Title", Width = 65, Height = 6, Expression = "[Fields.Name]" }] },
            new() { Name = "Detail", DataSourceName = "原有明细", ParentBandName = "Master", RelationName = edge.Name, Height = 8,
                Components = [new TextObject { Name = "Price", Width = 45, Height = 6, Expression = "[Fields.Price]" },
                    new TextObject { Name = "ParentName", Left = 50, Width = 70, Height = 6, Expression = "[Fields.原有主表.Name]" }] },
        ] }];
        if (reverse) model.DataSources.Reverse();
        ReportTemplateService templates = new([new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer(), new FrxReportTemplateSerializer()]);
        using MemoryStream content = new(); await templates.SaveAsync(content, "mapped." + format, model); content.Position = 0;
        var reopened = await templates.LoadAsync(content, "mapped." + format, new() { RejectUnsupportedContent = true });
        Assert.Equal(0, rows.Reads); Assert.Equal(0, lines.Reads);
        int connections = 0; options.CreateDbConnection = _ => { connections++; throw new InvalidOperationException("不得执行原模板SQL"); };
        var context = await new ReportDataService().ResolveAsync(reopened, options); BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(reopened, new() { ExecutionContext = context, EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        Assert.Equal(new[] { "映射主单", "7.25", "映射主单" }, layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).Select(component => Assert.IsType<TextLayoutContent>(component.Content).Text));
        Assert.Equal(0, connections); Assert.Equal(1, rows.Reads); Assert.Equal(1, lines.Reads);
        var rendering = ReportRenderServiceFactory.CreateDefault();
        string csv = Encoding.UTF8.GetString((await rendering.RenderAsync(new() { LayoutDocument = layout, Format = RenderFormat.Csv })).Content);
        Assert.Contains("映射主单", csv); Assert.Contains("7.25", csv);
        Assert.NotEmpty((await rendering.RenderAsync(new() { LayoutDocument = layout, Format = RenderFormat.Png })).Content);
        byte[] pdf = (await rendering.RenderAsync(new() { LayoutDocument = layout, Format = RenderFormat.Pdf })).Content;
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(pdf, 0, 5)); Assert.Equal(1, rows.Reads); Assert.Equal(1, lines.Reads);
        var preserved = reopened.DataSources.Single(source => source.Name == "原有主表");
        Assert.Equal("原有主表标题", preserved.Alias); Assert.Equal("原有姓名列标题", preserved.Fields.Single(field => field.Name == "Name").DisplayName);
        Assert.Equal(ReportDataSourceKind.Sql, preserved.Kind); Assert.Equal("must-not-run", preserved.Query);
        Assert.Equal("原有关联显示名", reopened.DataRelations.Single(relation => relation.ChildDataSourceName == "原有明细").Name);
        Assert.Equal(original.GetDataSourceName("Clinic.Orders"), ObjectDataGraph.Create(Array.Empty<Parent>(), "Clinic.Orders").GetDataSourceName("Clinic.Orders"));
    }
}
