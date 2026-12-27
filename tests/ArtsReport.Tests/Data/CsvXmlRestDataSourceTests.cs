using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Scripting;
using System.Text;

namespace ArtsReport.Tests.Data;

/// <summary>
/// 验证 CSV、XML 和 REST 数据源解析器与主报表管线的集成行为。
/// </summary>
public sealed class CsvXmlRestDataSourceTests
{
    /// <summary>验证 CSV 解析器支持引号字段、跨行文本、BOM 与声明类型转换。</summary>
    [Fact]
    public async Task CsvDataSourceParsesQuotedFieldsMultilineAndTypedSchema()
    {
        string csv = "\uFEFFId,Name,Amount,Active\r\n1,\"Alpha, \"\"Inc\"\"\",125.50,true\r\n2,\"Line1\nLine2\",,false\r\n";
        ReportDocument report = new()
        {
            DataSources =
            [
                new ReportDataSource
                {
                    Name = "Orders",
                    Kind = ReportDataSourceKind.Csv,
                    Source = "not-a-file",
                    Fields =
                    [
                        new ReportDataField { Name = "Id", DataType = "Int32" },
                        new ReportDataField { Name = "Name", DataType = "String" },
                        new ReportDataField { Name = "Amount", DataType = "Decimal" },
                        new ReportDataField { Name = "Active", DataType = "Boolean" },
                    ],
                },
            ],
        };

        ReportDataService service = new();
        ReportExecutionContext context = await service.ResolveAsync(report, new ReportDataResolveOptions
        {
            InlineCsvSources = { ["Orders"] = csv },
        });

        Assert.True(context.TryGetTable("Orders", out ReportDataTable? table));
        Assert.NotNull(table);
        Assert.Equal(2, table.Rows.Count);
        Assert.Equal(1, table.Rows[0].Get("Id"));
        Assert.Equal("Alpha, \"Inc\"", table.Rows[0].Get("Name"));
        Assert.Equal(125.50m, table.Rows[0].Get("Amount"));
        Assert.Equal(true, table.Rows[0].Get("Active"));
        Assert.Equal("Line1\nLine2", table.Rows[1].Get("Name"));
        Assert.Null(table.Rows[1].Get("Amount"));
        Assert.Equal(false, table.Rows[1].Get("Active"));
    }

    /// <summary>验证 CSV 解析器支持自定义分隔符及无表头列命名。</summary>
    [Fact]
    public async Task CsvDataSourceSupportsCustomDelimiterAndNoHeader()
    {
        string csv = "A01;30\nA02;45\n";
        ReportDocument report = new()
        {
            DataSources =
            [
                new ReportDataSource
                {
                    Name = "Items",
                    Kind = ReportDataSourceKind.Csv,
                    Source = csv,
                    Query = "separator=;;hasHeader=false",
                    Fields =
                    [
                        new ReportDataField { Name = "Code", DataType = "String" },
                        new ReportDataField { Name = "Qty", DataType = "Int32" },
                    ],
                },
            ],
        };

        ReportDataService service = new();
        ReportExecutionContext context = await service.ResolveAsync(report);

        Assert.True(context.TryGetTable("Items", out ReportDataTable? table));
        Assert.Equal(2, table!.Rows.Count);
        Assert.Equal("A01", table.Rows[0].Get("Code"));
        Assert.Equal(30, table.Rows[0].Get("Qty"));
        Assert.Equal(45, table.Rows[1].Get("Qty"));
    }

    /// <summary>验证 CSV 解析器拒绝未闭合引号与重复表头。</summary>
    [Fact]
    public async Task CsvDataSourceRejectsUnclosedQuoteAndDuplicateHeaders()
    {
        ReportDataService service = new();
        ReportDocument unclosed = new()
        {
            DataSources = [new ReportDataSource { Name = "Bad", Kind = ReportDataSourceKind.Csv, Source = "A,B\n\"unclosed,2" }],
        };
        await Assert.ThrowsAsync<ReportDataSourceException>(() => service.ResolveAsync(unclosed));

        ReportDocument duplicate = new()
        {
            DataSources = [new ReportDataSource { Name = "Dup", Kind = ReportDataSourceKind.Csv, Source = "Id,id\n1,2" }],
        };
        await Assert.ThrowsAsync<ReportDataSourceException>(() => service.ResolveAsync(duplicate));
    }

    /// <summary>验证 XML 解析器支持路径提取、属性、嵌套字段与类型转换。</summary>
    [Fact]
    public async Task XmlDataSourceParsesPathAttributesNestedFieldsAndTypes()
    {
        string xml = """
            <Response>
              <Orders>
                <Order id="101" status="Paid">
                  <Amount>88.25</Amount>
                  <Customer code="C-1"><Name>张三</Name></Customer>
                </Order>
                <Order id="102" status="Open">
                  <Amount>19.75</Amount>
                  <Customer code="C-2"><Name>李四</Name></Customer>
                </Order>
              </Orders>
            </Response>
            """;

        ReportDocument report = new()
        {
            DataSources =
            [
                new ReportDataSource
                {
                    Name = "Orders",
                    Kind = ReportDataSourceKind.Xml,
                    Query = "Orders/Order",
                    Fields =
                    [
                        new ReportDataField { Name = "id", DataType = "Int32" },
                        new ReportDataField { Name = "Amount", DataType = "Decimal" },
                        new ReportDataField { Name = "CustomerName", Path = "Customer.Name", DataType = "String" },
                        new ReportDataField { Name = "CustomerCode", Path = "Customer.@code", DataType = "String" },
                    ],
                },
            ],
        };

        ReportDataService service = new();
        ReportExecutionContext context = await service.ResolveAsync(report, new ReportDataResolveOptions
        {
            InlineXmlSources = { ["Orders"] = xml },
        });

        Assert.True(context.TryGetTable("Orders", out ReportDataTable? table));
        Assert.Equal(2, table!.Rows.Count);
        Assert.Equal(101, table.Rows[0].Get("id"));
        Assert.Equal("Paid", table.Rows[0].Get("@status"));
        Assert.Equal(88.25m, table.Rows[0].Get("Amount"));
        Assert.Equal("张三", table.Rows[0].Get("CustomerName"));
        Assert.Equal("C-1", table.Rows[0].Get("CustomerCode"));
        Assert.Equal("李四", table.Rows[1].Get("Customer.Name"));
    }

    /// <summary>验证 XML 解析器禁止 DTD 防止 XXE 攻击。</summary>
    [Fact]
    public async Task XmlDataSourceProhibitsDtdToPreventXxe()
    {
        string xxe = "<!DOCTYPE foo [<!ENTITY xxe \"secret\">]><Root><Item>&xxe;</Item></Root>";
        ReportDocument report = new()
        {
            DataSources = [new ReportDataSource { Name = "Sec", Kind = ReportDataSourceKind.Xml }],
        };

        ReportDataService service = new();
        await Assert.ThrowsAsync<ReportDataSourceException>(() => service.ResolveAsync(report, new ReportDataResolveOptions
        {
            InlineXmlSources = { ["Sec"] = xxe },
        }));
    }

    /// <summary>验证 REST 解析器支持参数占位符、请求头、请求体及 JSON 响应渲染闭环。</summary>
    [Fact]
    public async Task RestDataSourceExpandsParametersSendsRequestAndParsesJsonAndXml()
    {
        RestDataRequest? captured = null;
        ReportDocument report = new()
        {
            Parameters = [new ReportParameter { Name = "Tenant", DataType = "String", DefaultValue = "acme" }],
            DataConnections =
            [
                new ReportDataConnection
                {
                    Name = "ApiConn",
                    Provider = "Rest",
                    ConnectionString = "https://api.example.test/v1/",
                    CommandTimeout = 15,
                },
            ],
            DataSources =
            [
                new ReportDataSource
                {
                    Name = "RemoteOrders",
                    Kind = ReportDataSourceKind.Rest,
                    ConnectionName = "ApiConn",
                    Source = "tenants/{Tenant}/orders",
                    Query = "method=POST;path=data.items",
                    Parameters =
                    [
                        new ReportDataParameter { Name = "Header:X-Token", DefaultValue = "tok-123" },
                        new ReportDataParameter { Name = "page", DefaultValue = "2" },
                        new ReportDataParameter { Name = "Body", DefaultValue = "{\"active\":true}" },
                    ],
                    Fields =
                    [
                        new ReportDataField { Name = "OrderNo", DataType = "String" },
                        new ReportDataField { Name = "Total", DataType = "Decimal" },
                    ],
                },
            ],
            Pages =
            [
                new ReportPage
                {
                    Bands =
                    [
                        new ReportBand
                        {
                            Kind = ReportBandKind.Data,
                            DataSourceName = "RemoteOrders",
                            Components = [new TextObject { Text = "[Fields.OrderNo]:[Fields.Total]", Width = 60, Height = 8 }],
                        },
                    ],
                },
            ],
        };

        ReportDataService dataService = new();
        ReportExecutionContext context = await dataService.ResolveAsync(report, new ReportDataResolveOptions
        {
            SendRestRequest = (request, _) =>
            {
                captured = request;
                return Task.FromResult("""{"data":{"items":[{"OrderNo":"SO-1","Total":42.5}]}}""");
            },
        });

        Assert.NotNull(captured);
        Assert.Equal("POST", captured.Method);
        Assert.Equal("https://api.example.test/v1/tenants/acme/orders?page=2", captured.RequestUri.ToString());
        Assert.Equal("tok-123", captured.Headers["X-Token"]);
        Assert.Equal("{\"active\":true}", captured.Body);
        Assert.Equal(15, captured.TimeoutSeconds);

        BasicReportExpressionEvaluator evaluator = new();
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = context,
            EvaluateExpression = (expr, ctx) => evaluator.Evaluate(expr, new ExpressionEvaluationOptions { ExecutionContext = ctx }),
        });
        RenderResult html = await new HtmlReportRenderer().RenderAsync(new RenderContext
        {
            LayoutDocument = layout,
            Format = RenderFormat.Html,
        });
        Assert.Contains("SO-1:42.5", Encoding.UTF8.GetString(html.Content), StringComparison.Ordinal);

        // 验证 XML 响应自动识别并复用 XML 解析器。
        ReportDocument xmlRestReport = new()
        {
            DataSources =
            [
                new ReportDataSource
                {
                    Name = "XmlApi",
                    Kind = ReportDataSourceKind.Rest,
                    Source = "https://api.example.test/orders.xml",
                    Query = "path=Orders/Order",
                },
            ],
        };
        ReportExecutionContext xmlContext = await dataService.ResolveAsync(xmlRestReport, new ReportDataResolveOptions
        {
            SendRestRequest = (_, _) => Task.FromResult("<Orders><Order code=\"X9\"><Title>测试</Title></Order></Orders>"),
        });
        Assert.True(xmlContext.TryGetTable("XmlApi", out ReportDataTable? xmlTable));
        Assert.Single(xmlTable!.Rows);
        Assert.Equal("X9", xmlTable.Rows[0].Get("code"));
        Assert.Equal("测试", xmlTable.Rows[0].Get("Title"));
    }

    /// <summary>验证 REST 解析器拒绝未配置请求执行器及非 HTTP/HTTPS 协议。</summary>
    [Fact]
    public async Task RestDataSourceRejectsMissingExecutorAndNonHttpScheme()
    {
        ReportDataService service = new();
        ReportDocument report = new()
        {
            DataSources = [new ReportDataSource { Name = "Api", Kind = ReportDataSourceKind.Rest, Source = "https://api.example.test/data" }],
        };

        await Assert.ThrowsAsync<ReportDataSourceException>(() => service.ResolveAsync(report));

        ReportDocument fileScheme = new()
        {
            DataSources = [new ReportDataSource { Name = "Api", Kind = ReportDataSourceKind.Rest, Source = "file:///C:/secret.txt" }],
        };
        await Assert.ThrowsAsync<ReportDataSourceException>(() => service.ResolveAsync(fileScheme, new ReportDataResolveOptions
        {
            SendRestRequest = (_, _) => Task.FromResult("[]"),
        }));
    }
}
