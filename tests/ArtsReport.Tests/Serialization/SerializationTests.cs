using ArtsReport.Tests.Fixtures;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Serialization;

/// <summary>
/// 包含报表模板序列化测试。
/// </summary>
public sealed class SerializationTests
{
    /// <summary>同一服务并发写出文件和紧凑模板时，各自的排版与模型数据不能串用。</summary>
    [Fact]
    public async Task ConcurrentJsonWritersKeepFormattingAndDocumentsIndependent()
    {
        ReportTemplateService service = new();
        await Parallel.ForEachAsync(Enumerable.Range(0, 24), async (index, cancellationToken) =>
        {
            ReportDocument report = ReportTestFactory.CreateInvoiceReport();
            report.Author = $"作者 {index}";
            bool indent = index % 2 == 0;
            await using MemoryStream output = new();
            await service.SaveAsync(output, "report.artsreport.json", report,
                new ReportSaveOptions { WriteIndented = indent }, cancellationToken);
            Assert.Equal(indent, output.ToArray().Contains((byte)'\n'));
            output.Position = 0;
            var loaded = await service.LoadAsync(output, "report.artsreport.json", cancellationToken: cancellationToken);
            Assert.Equal(report.Author, loaded.Author);
        });
    }

    /// <summary>验证 JSON 与 XML 模板都能保留报表作者、说明、关键字和创建程序。</summary>
    [Theory]
    [InlineData("report-metadata.artsreport.json")]
    [InlineData("report-metadata.artsreport.xml")]
    public async Task ReportMetadataCanRoundTrip(string fileName)
    {
        ReportDocument report = ReportTestFactory.CreateInvoiceReport();
        report.Author = "FunnyArts 团队";
        report.Description = "生产报表元数据";
        report.Keywords = "销售,归档";
        report.Creator = "ArtsReport Designer";
        ReportTemplateService service = new();
        await using MemoryStream stream = new();
        await service.SaveAsync(stream, fileName, report);
        stream.Position = 0;
        ReportDocument loaded = await service.LoadAsync(stream, fileName);

        Assert.Equal(report.Author, loaded.Author);
        Assert.Equal(report.Description, loaded.Description);
        Assert.Equal(report.Keywords, loaded.Keywords);
        Assert.Equal(report.Creator, loaded.Creator);
    }

    /// <summary>验证 JSON 与 XML 模板都能保留图片商业视觉属性和嵌套内边距。</summary>
    [Theory]
    [InlineData("picture-effects.artsreport.json")]
    [InlineData("picture-effects.artsreport.xml")]
    public async Task PictureEffectsCanRoundTrip(string fileName)
    {
        ReportDocument report = ReportTestFactory.CreateInvoiceReport();
        ReportBand band = report.Pages[0].Bands[0];
        band.Components.Add(new PictureObject
        {
            Name = "PictureEffects",
            Width = 40,
            Height = 25,
            Angle = -45,
            Grayscale = true,
            Transparency = .35,
            Tile = true,
            ImageAlign = PictureImageAlign.Center_Right,
            Shape = PictureShape.Diamond,
            MaxWidth = 35,
            MaxHeight = 20,
            ShowErrorImage = true,
            TransparentColor = "#ff00ff",
            Padding = new PicturePadding { Left = 1, Top = 2, Right = 3, Bottom = 4 },
        });
        ReportTemplateService service = new();
        await using MemoryStream stream = new();
        await service.SaveAsync(stream, fileName, report);
        stream.Position = 0;
        ReportDocument loaded = await service.LoadAsync(stream, fileName);
        PictureObject picture = Assert.IsType<PictureObject>(loaded.Pages[0].Bands[0].Components.Single(component => component.Name == "PictureEffects"));
        Assert.Equal(-45, picture.Angle);
        Assert.True(picture.Grayscale);
        Assert.Equal(.35, picture.Transparency, precision: 5);
        Assert.True(picture.Tile);
        Assert.Equal(PictureImageAlign.Center_Right, picture.ImageAlign);
        Assert.Equal(PictureShape.Diamond, picture.Shape);
        Assert.Equal(35, picture.MaxWidth, precision: 5);
        Assert.Equal(20, picture.MaxHeight, precision: 5);
        Assert.True(picture.ShowErrorImage);
        Assert.Equal("#ff00ff", picture.TransparentColor);
        Assert.Equal(4, picture.Padding.Bottom, precision: 5);
    }

    /// <summary>
    /// 验证 JSON 模板可以往返读写。
    /// </summary>
    [Fact]
    public async Task JsonTemplateCanRoundTrip()
    {
        ReportTemplateService service = new();
        ReportDocument report = ReportTestFactory.CreateInvoiceReport();

        await using MemoryStream stream = new();
        await service.SaveAsync(stream, "invoice.artsreport.json", report);
        stream.Position = 0;

        ReportDocument loaded = await service.LoadAsync(stream, "invoice.artsreport.json");

        Assert.Equal(report.Name, loaded.Name);
        Assert.Single(loaded.Pages);
        Assert.Equal(3, loaded.Pages[0].Bands.Count);
    }

    /// <summary>验证 JSON 与 XML 模板均能保留设计器字段架构。</summary>
    [Theory]
    [InlineData("fields.artsreport.json")]
    [InlineData("fields.artsreport.xml")]
    public async Task DataFieldSchemaCanRoundTrip(string fileName)
    {
        ReportTemplateService service = new();
        ReportDocument report = ReportTestFactory.CreateInvoiceReport();
        report.DataSources[0].Fields.Add(new ReportDataField { Name = "Amount", DisplayName = "金额", DataType = "Decimal" });
        await using MemoryStream stream = new();
        await service.SaveAsync(stream, fileName, report);
        stream.Position = 0;
        ReportDocument loaded = await service.LoadAsync(stream, fileName);
        ReportDataField field = Assert.Single(loaded.DataSources[0].Fields);
        Assert.Equal("Amount", field.Name);
        Assert.Equal("金额", field.DisplayName);
        Assert.Equal("Decimal", field.DataType);
    }

    /// <summary>
    /// 验证 JSON 与 XML 模板都能完整保留分组分页属性。
    /// </summary>
    /// <param name="fileName">用于选择模板序列化器的文件名。</param>
    [Theory]
    [InlineData("group.artsreport.json")]
    [InlineData("group.artsreport.xml")]
    public async Task GroupPaginationPropertiesCanRoundTrip(string fileName)
    {
        ReportTemplateService service = new();
        ReportDocument report = ReportTestFactory.CreateInvoiceReport();
        ReportBand band = report.Pages[0].Bands.Single(item => item.Kind == ReportBandKind.Data);
        band.Kind = ReportBandKind.GroupHeader;
        band.GroupExpression = "[Fields.Category]";
        band.GroupHeaderName = "ParentGroup";
        band.ParentBandName = "MasterData";
        band.ParentKeyExpression = "Id";
        band.DetailKeyExpression = "OrderId";
        band.FilterExpression = "[Fields.Amount] >= 10";
        band.SortExpression = "[Fields.Amount]";
        band.SortDirection = ReportSortDirection.Descending;
        band.Components[0].ConditionalFormats =
        [
            new ReportConditionalFormat { Condition = "Fields.Amount < 0", Foreground = "#ff0000", Bold = true, Visible = true },
        ];        band.Sorts =
        [
            new ReportSortDefinition { Expression = "Fields.Category", Direction = ReportSortDirection.Ascending },
            new ReportSortDefinition { Expression = "Fields.Amount", Direction = ReportSortDirection.Descending },
        ];
        band.KeepTogether = true;
        band.KeepWithData = true;
        band.RepeatOnEveryPage = true;
        band.StartNewPage = true;
        band.ResetPageNumber = true;
        band.PrintOnBottom = true;
        band.CanBreak = true;
        band.Components[0].CanBreak = true;
        band.KeepDetail = true;

        await using MemoryStream stream = new();
        await service.SaveAsync(stream, fileName, report);
        stream.Position = 0;
        ReportDocument loaded = await service.LoadAsync(stream, fileName);

        ReportBand loadedBand = loaded.Pages[0].Bands.Single(item => item.Name == band.Name);
        Assert.Equal("[Fields.Category]", loadedBand.GroupExpression);
        Assert.Equal("ParentGroup", loadedBand.GroupHeaderName);
        Assert.Equal("MasterData", loadedBand.ParentBandName);
        Assert.Equal("Id", loadedBand.ParentKeyExpression);
        Assert.Equal("OrderId", loadedBand.DetailKeyExpression);
        Assert.Equal("[Fields.Amount] >= 10", loadedBand.FilterExpression);
        Assert.Equal("[Fields.Amount]", loadedBand.SortExpression);
        Assert.Equal(ReportSortDirection.Descending, loadedBand.SortDirection);
        ReportConditionalFormat loadedFormat = Assert.Single(loadedBand.Components[0].ConditionalFormats);
        Assert.Equal("Fields.Amount < 0", loadedFormat.Condition);
        Assert.Equal("#ff0000", loadedFormat.Foreground);
        Assert.True(loadedFormat.Bold);        Assert.Equal(2, loadedBand.Sorts.Count);
        Assert.Equal("Fields.Category", loadedBand.Sorts[0].Expression);
        Assert.Equal(ReportSortDirection.Descending, loadedBand.Sorts[1].Direction);
        Assert.True(loadedBand.KeepTogether);
        Assert.True(loadedBand.KeepWithData);
        Assert.True(loadedBand.RepeatOnEveryPage);
        Assert.True(loadedBand.StartNewPage);
        Assert.True(loadedBand.ResetPageNumber);
        Assert.True(loadedBand.PrintOnBottom);
        Assert.True(loadedBand.CanBreak);
        Assert.True(loadedBand.Components[0].CanBreak);
        Assert.True(loadedBand.KeepDetail);
    }
    /// <summary>
    /// 验证 XML 模板可以往返读写。
    /// </summary>
    [Fact]
    public async Task XmlTemplateCanRoundTrip()
    {
        ReportTemplateService service = new();
        ReportDocument report = ReportTestFactory.CreateInvoiceReport();

        await using MemoryStream stream = new();
        await service.SaveAsync(stream, "invoice.artsreport.xml", report);
        stream.Position = 0;

        ReportDocument loaded = await service.LoadAsync(stream, "invoice.artsreport.xml");

        Assert.Equal(report.Name, loaded.Name);
        Assert.IsType<TextObject>(loaded.Pages[0].Bands[0].Components[0]);
    }
    /// <summary>验证 JSON 与 XML 主格式均能保留连接通用配置和 Provider 扩展属性。</summary>
    [Theory]
    [InlineData("connection-options.artsreport.json")]
    [InlineData("connection-options.artsreport.xml")]
    public async Task DataConnectionProviderOptionsCanRoundTrip(string fileName)
    {
        ReportDocument report = new()
        {
            DataConnections =
            [
                new ReportDataConnection
                {
                    Name = "Main",
                    Alias = "主连接",
                    Enabled = false,
                    ReferenceName = "Host.Main",
                    Provider = "OracleDataConnection",
                    LoginPrompt = true,
                    CommandTimeout = 90,
                    CanContainProcedures = false,
                    ProviderOptions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["FetchSize"] = "250",
                        ["PluginMode"] = "Direct",
                    },
                },
            ],
        };
        ReportTemplateService service = new();
        await using MemoryStream stream = new();

        await service.SaveAsync(stream, fileName, report);
        stream.Position = 0;
        ReportDocument loaded = await service.LoadAsync(stream, fileName);

        ReportDataConnection connection = Assert.Single(loaded.DataConnections);
        Assert.Equal("主连接", connection.Alias);
        Assert.False(connection.Enabled);
        Assert.Equal("Host.Main", connection.ReferenceName);
        Assert.True(connection.LoginPrompt);
        Assert.Equal(90, connection.CommandTimeout);
        Assert.False(connection.CanContainProcedures);
        Assert.Equal("250", connection.ProviderOptions["FetchSize"]);
        Assert.Equal("Direct", connection.ProviderOptions["PluginMode"]);
    }

    /// <summary>验证数据源内部名称、显示别名、启用状态和宿主引用在 JSON/XML 主格式中独立往返。</summary>
    [Theory]
    [InlineData("data-source-identity.artsreport.json")]
    [InlineData("data-source-identity.artsreport.xml")]
    public async Task DataSourceIdentityMetadataCanRoundTrip(string fileName)
    {
        ReportDocument report = new()
        {
            DataSources =
            [
                new ReportDataSource
                {
                    Name = "OrdersTable",
                    Alias = "订单",
                    Enabled = false,
                    ReferenceName = "Host.Orders",
                    Kind = ReportDataSourceKind.Object,
                    Source = "orders",
                },
            ],
        };
        ReportTemplateService service = new();
        await using MemoryStream stream = new();

        await service.SaveAsync(stream, fileName, report);
        stream.Position = 0;
        ReportDocument loaded = await service.LoadAsync(stream, fileName);

        ReportDataSource source = Assert.Single(loaded.DataSources);
        Assert.Equal("OrdersTable", source.Name);
        Assert.Equal("订单", source.Alias);
        Assert.False(source.Enabled);
        Assert.Equal("Host.Orders", source.ReferenceName);
        Assert.Equal("orders", source.Source);
    }}
