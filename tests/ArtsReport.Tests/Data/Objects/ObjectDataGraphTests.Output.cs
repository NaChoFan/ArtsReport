using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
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
    /// <summary>点分/中文注册域使用独立内部Name，经FRX保存重开不丢数据表或关系。</summary>
    [Theory]
    [InlineData("Clinic.Orders")]
    [InlineData("挂号.单据")]
    public async Task ReferencePathsAreNotUsedAsFrxInternalSourceNames(string reference)
    {
        var graph = ObjectDataGraph.Create(new[] { new Parent { Lines = [new() { Price = 9m }] } }, reference);
        var (model, options) = Bind(graph, reference, reference + ".Lines");
        Assert.All(model.DataSources, source => Assert.DoesNotContain('.', source.Name));
        ReportTemplateService templates = new([new FrxReportTemplateSerializer()]); using MemoryStream stream = new();
        await templates.SaveAsync(stream, "graph.frx", model); stream.Position = 0; var reopened = await templates.LoadAsync(stream, "graph.frx", new() { RejectUnsupportedContent = true });
        Assert.Contains(reopened.DataSources, source => source.ReferenceName == reference);
        var result = await new ReportDataService().ResolveAsync(reopened, options);
        Assert.Equal(9m, Assert.Single(Table(graph, result, reference + ".Lines").Rows).Get("Price"));
    }

    /// <summary>图生成的平面字典/关系三格式往返后仍进正式布局、CSV、数值日期XLSX、PNG及PDF，复用布局不重查。</summary>
    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("frx")]
    public async Task GraphTablesRoundTripAndReachRealExports(string format)
    {
        DateTime createdAt = new(2026, 10, 30, 12, 34, 56);
        Probe<decimal?> tags = new([null, 12.5m]); Probe<Line> lines = new([new() { Price = 7.25m, CreatedAt = createdAt, Tags = tags }]);
        Probe<Parent> root = new([new() { Name = "对象图主单", Lines = lines }]); var graph = ObjectDataGraph.Create(root, "Orders");
        var (model, options) = Bind(graph, "Orders", "Orders.Lines", "Orders.Lines.Tags");
        model.Pages = [new() { Bands = [
            new() { Name = "Master", DataSourceName = "Orders", Height = 8, Components = [new TextObject { Name = "Title", Width = 70, Height = 6, Expression = "[Fields.Name]" }] },
            new() { Name = "Detail", DataSourceName = graph.GetDataSourceName("Orders.Lines"), ParentBandName = "Master", Height = 8,
                RelationName = model.DataRelations.Single(relation => relation.ChildDataSourceName == graph.GetDataSourceName("Orders.Lines")).Name,
                Components = [new TextObject { Name = "Price", Width = 45, Height = 6, Expression = "[Fields.Price]" },
                    new TextObject { Name = "CreatedAt", Left = 50, Width = 70, Height = 6, Expression = "[Fields.CreatedAt]", ValueFormat = new() { Kind = ReportValueFormatKind.Date, Format = "yyyy-MM-dd" } }] },
            new() { Name = "Leaf", DataSourceName = graph.GetDataSourceName("Orders.Lines.Tags"), ParentBandName = "Detail", Height = 8,
                RelationName = model.DataRelations.Single(relation => relation.ChildDataSourceName == graph.GetDataSourceName("Orders.Lines.Tags")).Name,
                Components = [new TextObject { Name = "Tag", Width = 45, Height = 6, Expression = "[Fields.Value]" }] },
        ] }];
        ReportTemplateService templates = new([new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer(), new FrxReportTemplateSerializer()]);
        using MemoryStream stream = new(); await templates.SaveAsync(stream, "graph." + format, model); stream.Position = 0;
        var reopened = await templates.LoadAsync(stream, "graph." + format, new() { RejectUnsupportedContent = true });
        Assert.Equal(0, root.Reads); Assert.Equal(0, lines.Reads); Assert.Equal(0, tags.Reads);
        var context = await new ReportDataService().ResolveAsync(reopened, options); BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(reopened, new() { ExecutionContext = context, EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        Assert.Equal(1, root.Reads); Assert.Equal(1, lines.Reads); Assert.Equal(1, tags.Reads);
        var rendering = ReportRenderServiceFactory.CreateDefault(); CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            string csv = Encoding.UTF8.GetString((await rendering.RenderAsync(new() { LayoutDocument = layout, Format = RenderFormat.Csv })).Content);
            Assert.Contains("对象图主单", csv); Assert.Contains("7.25", csv); Assert.Contains("12.5", csv); Assert.Contains("2026-10-30", csv);
            using MemoryStream xlsx = new((await rendering.RenderAsync(new() { LayoutDocument = layout, Format = RenderFormat.Xlsx })).Content);
            using ZipArchive zip = new(xlsx, ZipArchiveMode.Read); using var sheetStream = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open(); XDocument sheet = XDocument.Load(sheetStream);
            XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main"; string[] values = sheet.Descendants(ns + "v").Select(value => value.Value).ToArray();
            Assert.Contains("7.25", values); Assert.Contains("12.5", values);
            Assert.Contains(values, value => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && Math.Abs(number - createdAt.ToOADate()) < 1e-8);
            Assert.NotEmpty((await rendering.RenderAsync(new() { LayoutDocument = layout, Format = RenderFormat.Png })).Content);
            byte[] pdf = (await rendering.RenderAsync(new() { LayoutDocument = layout, Format = RenderFormat.Pdf })).Content; Assert.Equal("%PDF-", Encoding.ASCII.GetString(pdf, 0, 5));
        }
        finally { CultureInfo.CurrentCulture = previous; }
        Assert.Equal(1, root.Reads); Assert.Equal(1, lines.Reads); Assert.Equal(1, tags.Reads);
    }
}
