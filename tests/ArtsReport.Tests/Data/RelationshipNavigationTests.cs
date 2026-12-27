using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Data;

/// <summary>验证 FastReport 风格的关系父表字段路径可贯穿运行时表达式链路。</summary>
public sealed class RelationshipNavigationTests
{
    /// <summary>真实空键不能与字面文本NULL标记或空字符串碰撞；父表导航和嵌套明细共用同一身份规则。</summary>
    [Theory]
    [InlineData(false, false)] [InlineData(false, true)]
    [InlineData(true, false)] [InlineData(true, true)]
    public async Task NullCompositeKeysDoNotMatchLiteralNullMarker(bool nested, bool databaseNull)
    {
        ReportDataRelation relation = new() { Name = "Parent", ParentDataSourceName = "Parents", ChildDataSourceName = "Children",
            ParentColumns = "Partition,Key", ChildColumns = "Partition,Fk" };
        ReportBand child = new() { Name = "ChildData", Kind = ReportBandKind.Data, DataSourceName = "Children", Height = 8,
            Components = [new TextObject { Width = 70, Height = 6, Expression = nested ? "[Fields.Label]" : "[Fields.Parent.Name]" }] };
        ReportDocument report = new() { DataRelations = [relation], Pages = [new() { Bands = [child] }] };
        if (nested)
        {
            child.ParentBandName = "ParentData";
            child.RelationName = "Parent";
            report.Pages[0].Bands.Insert(0, new() { Name = "ParentData", Kind = ReportBandKind.Data, DataSourceName = "Parents", Height = 8,
                Components = [new TextObject { Width = 70, Height = 6, Expression = "[Fields.Name]" }] });
        }
        ReportExecutionContext execution = new();
        execution.SetTable(new("Parents", [
            Row("Key", databaseNull ? DBNull.Value : null, "Name", "空键父行"),
            Row("Key", "<NULL>", "Name", "文本父行"),
            Row("Key", "", "Name", "空文本父行") ]));
        execution.SetTable(new("Children", [
            Row("Fk", null, "Label", "空键明细"),
            Row("Fk", "<NULL>", "Label", "文本明细"),
            Row("Fk", "", "Label", "空文本明细") ]));
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new()
        {
            ExecutionContext = execution,
            EvaluateExpression = (expression, context) => evaluator.Evaluate(expression, new() { ExecutionContext = context })
        });
        string[] actual = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)
            .Select(component => Assert.IsType<TextLayoutContent>(component.Content).Text).ToArray();
        Assert.Equal(nested ? new[] { "空键父行", "空键明细", "文本父行", "文本明细", "空文本父行", "空文本明细" }
            : new[] { "空键父行", "文本父行", "空文本父行" }, actual);

        static ReportDataRow Row(string keyName, object? key, string labelName, string label) =>
            new(new Dictionary<string, object?> { ["Partition"] = "同组|:分隔符", [keyName] = key, [labelName] = label });
    }

    /// <summary>验证多级父表导航可参与计算字段、过滤、排序和文本组件布局。</summary>
    [Fact]
    public async Task RelatedParentFieldsDriveCalculatedFieldsFilteringSortingAndText()
    {
        ReportDataSource departments = new() { Name = "Departments", Fields = [new ReportDataField { Name = "Id" }, new ReportDataField { Name = "Name" }] };
        ReportDataSource categories = new() { Name = "Categories", Fields = [new ReportDataField { Name = "Id" }, new ReportDataField { Name = "DepartmentId" }, new ReportDataField { Name = "Name" }, new ReportDataField { Name = "Region" }] };
        ReportDataSource products = new()
        {
            Name = "Products",
            Fields =
            [
                new ReportDataField { Name = "Id" },
                new ReportDataField { Name = "CategoryId" },
                new ReportDataField { Name = "Name" },
                new ReportDataField { Name = "ParentLabel", Expression = "[Fields.Categories.Departments.Name]" },
            ],
        };
        ReportBand band = new()
        {
            Name = "ProductsData",
            Kind = ReportBandKind.Data,
            DataSourceName = "Products",
            Height = 10,
            FilterExpression = "[Fields.Categories.Region] == \"North\"",
            Sorts = [new ReportSortDefinition { Expression = "[Fields.Categories.Name]", Direction = ReportSortDirection.Ascending }],
            Components =
            [
                new TextObject { Name = "CategoryText", Width = 40, Height = 8, Expression = "[Fields.Categories.Name]" },
                new TextObject { Name = "DepartmentText", Left = 45, Width = 40, Height = 8, Expression = "[Fields.ParentLabel]" },
            ],
        };
        ReportDocument report = new()
        {
            DataSources = [departments, categories, products],
            DataRelations =
            [
                new ReportDataRelation { Name = "CategoriesDepartments", ParentDataSourceName = "Departments", ChildDataSourceName = "Categories", ParentColumns = "Id", ChildColumns = "DepartmentId" },
                new ReportDataRelation { Name = "ProductsCategories", ParentDataSourceName = "Categories", ChildDataSourceName = "Products", ParentColumns = "Id", ChildColumns = "CategoryId" },
            ],
            Pages = [new ReportPage { Bands = [band] }],
        };
        ReportExecutionContext execution = new();
        execution.SetTable(new ReportDataTable("Departments",
        [
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 1, ["Name"] = "Hardware" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 2, ["Name"] = "Software" }),
        ]));
        execution.SetTable(new ReportDataTable("Categories",
        [
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 10, ["DepartmentId"] = 1, ["Name"] = "Zeta", ["Region"] = "North" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 20, ["DepartmentId"] = 2, ["Name"] = "Alpha", ["Region"] = "North" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 30, ["DepartmentId"] = 1, ["Name"] = "Hidden", ["Region"] = "South" }),
        ]));
        ReportDataRow zeta = new(new Dictionary<string, object?> { ["Id"] = 100, ["CategoryId"] = 10, ["Name"] = "Z" });
        ReportDataRow alpha = new(new Dictionary<string, object?> { ["Id"] = 200, ["CategoryId"] = 20, ["Name"] = "A" });
        ReportDataRow hidden = new(new Dictionary<string, object?> { ["Id"] = 300, ["CategoryId"] = 30, ["Name"] = "H" });
        execution.SetTable(new ReportDataTable("Products", [zeta, alpha, hidden]));
        BasicReportExpressionEvaluator evaluator = new();

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = execution,
            EvaluateExpression = (expression, context) => evaluator.Evaluate(expression, new ExpressionEvaluationOptions { ExecutionContext = context }),
        });

        List<LayoutBand> rows = Assert.Single(layout.Pages).Bands.Where(item => item.Kind == ReportBandKind.Data).ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal(["Alpha", "Zeta"], rows.Select(item => Assert.IsType<TextLayoutContent>(item.Components[0].Content).Text));
        Assert.Equal(["Software", "Hardware"], rows.Select(item => Assert.IsType<TextLayoutContent>(item.Components[1].Content).Text));
        Assert.Equal("Hardware", zeta.Get("ParentLabel"));
        Assert.Equal("Software", alpha.Get("ParentLabel"));
        Assert.Equal("Hardware", hidden.Get("ParentLabel"));
        Assert.Null(execution.CurrentDataSourceName);
        Assert.Null(execution.ResolveRelatedFieldValue);
    }

    /// <summary>验证关系名称也可作为路径段，兼容别名与父数据源名称不同的模板。</summary>
    [Fact]
    public async Task RelationNameCanBeUsedAsParentPathSegment()
    {
        ReportDocument report = new()
        {
            DataRelations = [new ReportDataRelation { Name = "Category", ParentDataSourceName = "Categories", ChildDataSourceName = "Products", ParentColumns = "Id", ChildColumns = "CategoryId" }],
            Pages = [new ReportPage { Bands = [new ReportBand { Name = "Data1", Kind = ReportBandKind.Data, DataSourceName = "Products", Height = 10, Components = [new TextObject { Width = 40, Height = 8, Expression = "[Fields.Category.Name]" }] }] }],
        };
        ReportExecutionContext execution = new();
        execution.SetTable(new ReportDataTable("Categories", [new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 7, ["Name"] = "饮料" })]));
        execution.SetTable(new ReportDataTable("Products", [new ReportDataRow(new Dictionary<string, object?> { ["CategoryId"] = 7 })]));
        BasicReportExpressionEvaluator evaluator = new();

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = execution,
            EvaluateExpression = (expression, context) => evaluator.Evaluate(expression, new ExpressionEvaluationOptions { ExecutionContext = context }),
        });

        Assert.Equal("饮料", Assert.IsType<TextLayoutContent>(Assert.Single(Assert.Single(layout.Pages).Bands).Components[0].Content).Text);
    }
}
