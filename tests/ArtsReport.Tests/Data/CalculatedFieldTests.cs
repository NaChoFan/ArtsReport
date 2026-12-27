using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Data;

/// <summary>验证计算字段从模型、运行时到 FRX 兼容层的完整链路。</summary>
public sealed class CalculatedFieldTests
{
    /// <summary>验证计算字段按依赖顺序求值，并可参与数据带过滤、排序和文本输出。</summary>
    [Fact]
    public async Task CalculatedFieldsDriveFilteringSortingAndComponents()
    {
        ReportDataSource source = new() { Name = "Items" };
        source.Fields.Add(new ReportDataField { Name = "Price", DataType = "Decimal" });
        source.Fields.Add(new ReportDataField { Name = "Quantity", DataType = "Int32" });
        source.Fields.Add(new ReportDataField { Name = "Tax", DataType = "Decimal", Expression = "[Fields.Total] * 0.1" });
        source.Fields.Add(new ReportDataField { Name = "Total", DataType = "Decimal", Expression = "[Fields.Price] * [Fields.Quantity]" });
        ReportBand band = new() { Name = "Data1", Kind = ReportBandKind.Data, DataSourceName = "Items", Height = 10, FilterExpression = "[Fields.Total] >= 10", SortExpression = "[Fields.Total]", SortDirection = ReportSortDirection.Descending };
        band.Components.Add(new TextObject { Name = "TaxText", Width = 40, Height = 8, Expression = "[Fields.Tax]" });
        ReportDocument report = new() { DataSources = [source], Pages = [new ReportPage { Bands = [band] }] };
        ReportExecutionContext execution = new();
        ReportDataRow first = new(new Dictionary<string, object?> { ["Price"] = 4m, ["Quantity"] = 2 });
        ReportDataRow second = new(new Dictionary<string, object?> { ["Price"] = 6m, ["Quantity"] = 3 });
        execution.SetTable(new ReportDataTable("Items", [first, second]));
        BasicReportExpressionEvaluator evaluator = new();

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = execution,
            EvaluateExpression = (expression, context) => evaluator.Evaluate(expression, new ExpressionEvaluationOptions { ExecutionContext = context }),
        });

        LayoutBand dataBand = Assert.Single(Assert.Single(layout.Pages).Bands.Where(item => item.Kind == ReportBandKind.Data));
        Assert.Equal("1.8", Assert.IsType<TextLayoutContent>(Assert.Single(dataBand.Components).Content).Text);
        Assert.Equal(18m, Convert.ToDecimal(second.Get("Total")));
        Assert.Equal(1.8m, Convert.ToDecimal(second.Get("Tax")));
        Assert.Equal(8m, Convert.ToDecimal(first.Get("Total")));
    }

    /// <summary>验证循环依赖会得到明确模板错误，而不是静默输出空值。</summary>
    [Fact]
    public async Task CalculatedFieldCycleIsRejected()
    {
        ReportDataSource source = new() { Name = "Items", Fields = [new ReportDataField { Name = "A", Expression = "[Fields.B] + 1" }, new ReportDataField { Name = "B", Expression = "[Fields.A] + 1" }] };
        ReportDocument report = new() { DataSources = [source] };
        ReportExecutionContext execution = new();
        execution.SetTable(new ReportDataTable("Items", [new ReportDataRow()]));

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() => new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions { ExecutionContext = execution, EvaluateExpression = (_, _) => 0 }));

        Assert.Contains("循环引用", exception.Message);
    }

    /// <summary>验证 FastReport CalculatedColumn 可以导入并按原语义写回 FRX。</summary>
    [Fact]
    public async Task FrxCalculatedColumnRoundTrips()
    {
        const string frx = """
            <Report><Dictionary><TableDataSource Name="Orders" Alias="Orders">
              <Column Name="Price" DataType="System.Decimal" />
              <CalculatedColumn Name="Total" Alias="合计" DataType="System.Decimal" Expression="[Orders.Price] * 2" />
            </TableDataSource></Dictionary></Report>
            """;
        FrxReportTemplateSerializer serializer = new();
        await using MemoryStream input = new(Encoding.UTF8.GetBytes(frx));
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());

        ReportDataField calculated = report.DataSources[0].Fields.Single(field => field.Name == "Total");
        Assert.Equal("[Fields.Price] * 2", calculated.Expression);
        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        string exported = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains("CalculatedColumn", exported);
        Assert.Contains("Expression=\"[Orders.Price] * 2\"", exported);
    }
}
