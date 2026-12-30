using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Pdf;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Serialization;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Compatibility;

/// <summary>
/// 验证 FastReport DataBand 商业输出属性的模板往返与运行时语义。
/// </summary>
public sealed class FastReportDataBandOutputTests
{
    /// <summary>验证显式基础标记沿用普通文本的对齐，忽略事件及外链，未启用时逐字显示。</summary>
    [Fact]
    public async Task HtmlTagsAllowOnlyInlineFormattingAndKeepPlainOutput()
    {
        const string frx = """
            <Report><ReportPage Name="Page1"><ReportTitleBand Name="Heading" Height="150">
              <TextObject Name="Formatted" Width="400" Height="80" HorzAlign="Justify" TextRenderType="HtmlTags"
                Text="&lt;b onclick='discard()'&gt;A&lt;/b&gt; &lt;font color='red'&gt;B&lt;/font&gt; &lt;i&gt;C&lt;/i&gt;&lt;img src='bad.png'&gt;"/>
              <TextObject Name="Plain" Top="85" Width="400" Height="50" Text="&lt;b&gt;A&lt;/b&gt;"/>
            </ReportTitleBand></ReportPage></Report>
            """;
        FrxReportTemplateSerializer serializer = new();
        await using MemoryStream input = new(Encoding.UTF8.GetBytes(frx));
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        ReportLayoutDocument layout = await LayoutAsync(report, new ReportExecutionContext());
        TextLayoutContent first = Assert.IsType<TextLayoutContent>(layout.Pages[0].Bands[0].Components[0].Content);
        Assert.Equal("A B C", first.Text);
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(
            new RenderContext { LayoutDocument = layout })).Content);
        Assert.Contains("<b>A</b> <span style=\"color:red\">B</span> <i>C</i>", html);
        Assert.Contains("text-align:justify", html);
        Assert.Contains("&lt;b&gt;A&lt;/b&gt;", html);
        Assert.DoesNotContain("discard()", html);
        Assert.DoesNotContain("bad.png", html);
        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        output.Position = 0;
        Assert.Equal("HtmlTags", Assert.Single(XDocument.Load(output).Descendants("TextObject")
            .Attributes("TextRenderType")).Value);
    }

    /// <summary>旧式RichObject的显式回车必须成为安全分页点，与LF生成相同页面和文字顺序。</summary>
    [Theory]
    [InlineData("\r")]
    [InlineData("\r\n")]
    [InlineData("\n")]
    public async Task OldRichTextBreakStylePreservesNewlineEncodings(string separator)
    {
        await using FileStream input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-richtext-can-break.frx"));
        ReportDocument report = await new FrxReportTemplateSerializer().ReadAsync(input, new ReportLoadOptions());
        ReportBand band = Assert.Single(report.Pages[0].Bands.Where(item => item.Name == "RichBreakData"));
        RichTextObject rich = Assert.IsType<RichTextObject>(Assert.Single(band.Components));
        rich.IsHtml = false;
        rich.OldBreakStyle = true;
        string[] expected = ["第一行", "第二行", "第三行", "第四行"];
        rich.Content = string.Join("\n", expected);
        ReportLayoutDocument baseline = await LayoutAsync(report, new ReportExecutionContext());
        rich.Content = string.Join(separator, expected);
        ReportLayoutDocument actual = await LayoutAsync(report, new ReportExecutionContext());
        Assert.True(actual.Pages.Count > 1);
        Assert.Equal(baseline.Pages.Count, actual.Pages.Count);
        string[] lines = actual.Pages.SelectMany(page => Bands(page, "RichBreakData"))
            .SelectMany(part => part.Components).Where(component => component.SourceName == "RichBody")
            .SelectMany(component => Assert.IsType<RichTextLayoutContent>(component.Content).Content.Split('\n')).ToArray();
        Assert.Equal(expected, lines);
    }

    /// <summary>
    /// 验证 MaxRows 在过滤和排序后限制输出，并且 PrintIfDatasourceEmpty 为零记录保留一次带输出。
    /// </summary>
    [Fact]
    public async Task FrxDataBandOutputOptionsRoundTripAndAffectLayout()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-databand-output.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());

        ReportBand band = Assert.Single(Assert.Single(report.Pages).Bands);
        Assert.Equal(2, band.MaxRows);
        Assert.True(band.PrintIfDataSourceEmpty);
        Assert.Equal("[Fields.Amount] >= 10", band.FilterExpression);
        Assert.Equal(ReportSortDirection.Descending, Assert.Single(band.Sorts).Direction);

        ReportExecutionContext populated = new();
        populated.SetTable(new ReportDataTable("Orders",
        [
            Row(1, 5m),
            Row(2, 20m),
            Row(3, 30m),
            Row(4, 15m),
        ]));
        ReportLayoutDocument populatedLayout = await LayoutAsync(report, populated);
        string[] values = populatedLayout.Pages.SelectMany(page => page.Bands)
            .Where(item => item.SourceName == "OrdersBand")
            .SelectMany(item => item.Components)
            .Select(item => Assert.IsType<TextLayoutContent>(item.Content).Text)
            .ToArray();
        Assert.Equal(["3", "2"], values);

        ReportExecutionContext empty = new();
        empty.SetTable(new ReportDataTable("Orders", []));
        ReportLayoutDocument emptyLayout = await LayoutAsync(report, empty);
        LayoutBand emptyBand = Assert.Single(Assert.Single(emptyLayout.Pages).Bands.Where(item => item.SourceName == "OrdersBand"));
        Assert.Equal(string.Empty, Assert.IsType<TextLayoutContent>(Assert.Single(emptyBand.Components).Content).Text);

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        output.Position = 0;
        XElement writtenBand = Assert.Single(XDocument.Load(output).Descendants("DataBand"));
        Assert.Equal("2", writtenBand.Attribute("MaxRows")?.Value);
        Assert.Equal("true", writtenBand.Attribute("PrintIfDatasourceEmpty")?.Value, ignoreCase: true);
        output.Position = 0;
        ReportBand roundTripped = Assert.Single(Assert.Single((await serializer.ReadAsync(output, new ReportLoadOptions())).Pages).Bands);
        Assert.Equal(2, roundTripped.MaxRows);
        Assert.True(roundTripped.PrintIfDataSourceEmpty);
    }

    /// <summary>验证无数据源 DataBand 的 RowCount 按商业版语义重复布局并可双向写回。</summary>
    [Fact]
    public async Task FrxVirtualDataBandRowCountRoundTripsAndRepeatsLayout()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-virtual-databand.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        ReportBand band = Assert.Single(Assert.Single(report.Pages).Bands);
        Assert.Null(band.DataSourceName);
        Assert.Equal(3, band.RowCount);

        ReportLayoutDocument layout = await LayoutAsync(report, new ReportExecutionContext());
        LayoutBand[] rows = Assert.Single(layout.Pages).Bands.Where(item => item.SourceName == "LabelBand").ToArray();
        Assert.Equal(3, rows.Length);
        Assert.All(rows, row => Assert.Equal("固定标签", Assert.IsType<TextLayoutContent>(Assert.Single(row.Components).Content).Text));

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        output.Position = 0;
        XElement written = Assert.Single(XDocument.Load(output).Descendants("DataBand"));
        Assert.Equal("3", written.Attribute("RowCount")?.Value);
        output.Position = 0;
        Assert.Equal(3, Assert.Single(Assert.Single((await serializer.ReadAsync(output, new ReportLoadOptions())).Pages).Bands).RowCount);
    }

    /// <summary>验证 AcrossThenDown 按先横后纵顺序放置记录，并保持 FastReport Columns 属性双向兼容。</summary>
    [Fact]
    public async Task FrxDataBandAcrossThenDownColumnsRoundTripAndLayout()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-databand-columns.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        ReportBand band = Assert.Single(Assert.Single(report.Pages).Bands);
        Assert.Equal(2, band.ColumnCount);
        Assert.InRange(band.ColumnWidth, 49.98, 50.02);
        Assert.Equal(DataBandColumnLayout.AcrossThenDown, band.ColumnLayout);

        LayoutBand[] rows = Assert.Single((await LayoutAsync(report, new ReportExecutionContext())).Pages).Bands
            .Where(item => item.SourceName == "LabelBand").ToArray();
        Assert.Equal(5, rows.Length);
        Assert.Equal([0d, 50d, 0d, 50d, 0d], rows.Select(row => row.Bounds.Left).ToArray(), new DoubleArrayComparer(.02));
        Assert.Equal([0d, 0d, 5d, 5d, 10d], rows.Select(row => row.Bounds.Top).ToArray(), new DoubleArrayComparer(.02));
        Assert.Equal([0d, 50d, 0d, 50d, 0d], rows.Select(row => Assert.Single(row.Components).Bounds.Left).ToArray(), new DoubleArrayComparer(.02));

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        output.Position = 0;
        XElement written = Assert.Single(XDocument.Load(output).Descendants("DataBand"));
        Assert.Equal("2", written.Attribute("Columns.Count")?.Value);
        Assert.Equal("AcrossThenDown", written.Attribute("Columns.Layout")?.Value);
        output.Position = 0;
        ReportBand roundTripped = Assert.Single(Assert.Single((await serializer.ReadAsync(output, new ReportLoadOptions())).Pages).Bands);
        Assert.Equal(2, roundTripped.ColumnCount);
        Assert.InRange(roundTripped.ColumnWidth, 49.98, 50.02);
    }

    /// <summary>验证 DownThenAcross 先填满纵向栏、再切换右栏、全栏满后分页，并正确收束汇总与页脚。</summary>
    [Fact]
    public async Task FrxDataBandDownThenAcrossColumnsFlowAcrossColumnsAndPages()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-databand-down-columns.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        ReportBand band = Assert.Single(Assert.Single(report.Pages).Bands.Where(item => item.Name == "LabelBand"));
        Assert.Equal(2, band.ColumnCount);
        Assert.Equal(DataBandColumnLayout.DownThenAcross, band.ColumnLayout);

        ReportLayoutDocument layout = await LayoutAsync(report, new ReportExecutionContext());
        Assert.Equal(2, layout.Pages.Count);
        LayoutBand[] firstPageRows = layout.Pages[0].Bands.Where(item => item.SourceName == "LabelBand").ToArray();
        Assert.Equal(8, firstPageRows.Length);
        Assert.Equal([0d, 0d, 0d, 0d, 50d, 50d, 50d, 50d], firstPageRows.Select(row => row.Bounds.Left).ToArray(), new DoubleArrayComparer(.02));
        Assert.Equal([5d, 15d, 25d, 35d, 5d, 15d, 25d, 35d], firstPageRows.Select(row => row.Bounds.Top).ToArray(), new DoubleArrayComparer(.02));
        LayoutBand firstFooter = Assert.Single(layout.Pages[0].Bands.Where(item => item.SourceName == "PageFooter1"));
        Assert.Equal(45, firstFooter.Bounds.Top, 2);
        Assert.Equal("8", Assert.IsType<TextLayoutContent>(Assert.Single(firstFooter.Components).Content).Text);

        LayoutBand[] secondPageRows = layout.Pages[1].Bands.Where(item => item.SourceName == "LabelBand").ToArray();
        Assert.Equal(2, secondPageRows.Length);
        Assert.All(secondPageRows, row => Assert.InRange(row.Bounds.Left, -.01, .01));
        Assert.Equal([5d, 15d], secondPageRows.Select(row => row.Bounds.Top).ToArray(), new DoubleArrayComparer(.02));
        Assert.Equal(25, Assert.Single(layout.Pages[1].Bands.Where(item => item.SourceName == "Summary1")).Bounds.Top, 2);
        LayoutBand secondFooter = Assert.Single(layout.Pages[1].Bands.Where(item => item.SourceName == "PageFooter1"));
        Assert.Equal(45, secondFooter.Bounds.Top, 2);
        Assert.Equal("2", Assert.IsType<TextLayoutContent>(Assert.Single(secondFooter.Components).Content).Text);

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        output.Position = 0;
        XElement written = Assert.Single(XDocument.Load(output).Descendants("DataBand"));
        Assert.Equal("DownThenAcross", written.Attribute("Columns.Layout")?.Value);
        output.Position = 0;
        ReportBand roundTripped = Assert.Single(Assert.Single((await serializer.ReadAsync(output, new ReportLoadOptions())).Pages).Bands.Where(item => item.Name == "LabelBand"));
        Assert.Equal(DataBandColumnLayout.DownThenAcross, roundTripped.ColumnLayout);
    }

    /// <summary>验证主 DataBand 与递归从 DataBand 作为整块参与两种分栏方向，不拆散主从记录。</summary>
    [Fact]
    public async Task FrxMasterDetailDataBandsFlowAsColumnBlocks()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-master-detail-columns.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        ReportBand masterBand = Assert.Single(Assert.Single(report.Pages).Bands.Where(item => item.Name == "MasterData"));
        ReportBand detailBand = Assert.Single(Assert.Single(report.Pages).Bands.Where(item => item.Name == "DetailData"));
        Assert.Equal("MasterData", detailBand.ParentBandName);

        ReportExecutionContext context = CreateMasterDetailContext();
        ReportLayoutDocument across = await LayoutAsync(report, context);
        Assert.Single(across.Pages);
        LayoutBand[] acrossMasters = across.Pages[0].Bands.Where(item => item.SourceName == "MasterData").ToArray();
        Assert.Equal([0d, 50d, 0d], acrossMasters.Select(item => item.Bounds.Left).ToArray(), new DoubleArrayComparer(.02));
        Assert.Equal([0d, 0d, 11d], acrossMasters.Select(item => item.Bounds.Top).ToArray(), new DoubleArrayComparer(.02));
        Assert.Equal(["主一", "主二", "主三"], acrossMasters.Select(GetSingleText).ToArray());
        LayoutBand[] acrossDetails = across.Pages[0].Bands.Where(item => item.SourceName == "DetailData").ToArray();
        Assert.Equal([0d, 0d, 50d, 0d, 0d], acrossDetails.Select(item => item.Bounds.Left).ToArray(), new DoubleArrayComparer(.02));
        Assert.Equal([5d, 8d, 5d, 16d, 19d], acrossDetails.Select(item => item.Bounds.Top).ToArray(), new DoubleArrayComparer(.02));
        Assert.Equal(["明细 A", "明细 B", "明细 C", "明细 D", "明细 E"], acrossDetails.Select(GetSingleText).ToArray());
        Assert.Equal(22, Assert.Single(across.Pages[0].Bands.Where(item => item.SourceName == "Summary1")).Bounds.Top, 2);

        masterBand.ColumnLayout = DataBandColumnLayout.DownThenAcross;
        report.Pages[0].Settings.Height = 20;
        ReportLayoutDocument down = await LayoutAsync(report, CreateMasterDetailContext());
        LayoutBand[] firstPageMasters = down.Pages[0].Bands.Where(item => item.SourceName == "MasterData").ToArray();
        Assert.Equal([0d, 0d, 50d], firstPageMasters.Select(item => item.Bounds.Left).ToArray(), new DoubleArrayComparer(.02));
        Assert.Equal([0d, 11d, 0d], firstPageMasters.Select(item => item.Bounds.Top).ToArray(), new DoubleArrayComparer(.02));
        Assert.Equal(["主一", "主二", "主三"], firstPageMasters.Select(GetSingleText).ToArray());
        LayoutBand[] firstPageDetails = down.Pages[0].Bands.Where(item => item.SourceName == "DetailData").ToArray();
        Assert.Equal([0d, 0d, 0d, 50d, 50d], firstPageDetails.Select(item => item.Bounds.Left).ToArray(), new DoubleArrayComparer(.02));
        Assert.Equal([5d, 8d, 16d, 5d, 8d], firstPageDetails.Select(item => item.Bounds.Top).ToArray(), new DoubleArrayComparer(.02));
        Assert.Equal(["明细 A", "明细 B", "明细 C", "明细 D", "明细 E"], firstPageDetails.Select(GetSingleText).ToArray());
        Assert.Equal("结束", Assert.IsType<TextLayoutContent>(Assert.Single(Assert.Single(down.Pages[1].Bands.Where(item => item.SourceName == "Summary1")).Components).Content).Text);
    }

    /// <summary>验证 GroupHeader 和 GroupFooter 保持整页宽度，每个分组独立重置两种 DataBand 列流。</summary>
    [Fact]
    public async Task FrxGroupedDataBandColumnsResetForEveryGroup()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-group-columns.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        ReportPage page = Assert.Single(report.Pages);
        ReportBand dataBand = Assert.Single(page.Bands.Where(item => item.Name == "OrdersData"));
        Assert.Equal(2, dataBand.ColumnCount);

        ReportLayoutDocument across = await LayoutAsync(report, CreateGroupedColumnsContext());
        Assert.Single(across.Pages);
        LayoutBand[] acrossHeaders = across.Pages[0].Bands.Where(item => item.SourceName == "CategoryHeader").ToArray();
        Assert.Equal([0d, 25d], acrossHeaders.Select(item => item.Bounds.Top).ToArray(), new DoubleArrayComparer(.02));
        Assert.Equal(["A", "B"], acrossHeaders.Select(GetSingleText).ToArray());
        LayoutBand[] acrossRows = across.Pages[0].Bands.Where(item => item.SourceName == "OrdersData").ToArray();
        Assert.Equal([0d, 50d, 0d, 50d, 0d, 0d, 50d, 0d], acrossRows.Select(item => item.Bounds.Left).ToArray(), new DoubleArrayComparer(.02));
        Assert.Equal([5d, 5d, 10d, 10d, 15d, 30d, 30d, 35d], acrossRows.Select(item => item.Bounds.Top).ToArray(), new DoubleArrayComparer(.02));
        Assert.Equal(["A1", "A2", "A3", "A4", "A5", "B1", "B2", "B3"], acrossRows.Select(GetSingleText).ToArray());
        LayoutBand[] acrossFooters = across.Pages[0].Bands.Where(item => item.SourceName == "CategoryFooter").ToArray();
        Assert.Equal([20d, 40d], acrossFooters.Select(item => item.Bounds.Top).ToArray(), new DoubleArrayComparer(.02));
        Assert.Equal(["5", "3"], acrossFooters.Select(GetSingleText).ToArray());

        dataBand.ColumnLayout = DataBandColumnLayout.DownThenAcross;
        page.Settings.Height = 15;
        ReportLayoutDocument down = await LayoutAsync(report, CreateGroupedColumnsContext());
        Assert.Equal(4, down.Pages.Count);
        LayoutBand[] firstGroupRows = down.Pages[0].Bands.Where(item => item.SourceName == "OrdersData").ToArray();
        Assert.Equal([0d, 0d, 50d, 50d], firstGroupRows.Select(item => item.Bounds.Left).ToArray(), new DoubleArrayComparer(.02));
        Assert.Equal([5d, 10d, 5d, 10d], firstGroupRows.Select(item => item.Bounds.Top).ToArray(), new DoubleArrayComparer(.02));
        Assert.Equal("A", GetSingleText(Assert.Single(down.Pages[1].Bands.Where(item => item.SourceName == "CategoryHeader"))));
        Assert.Equal("A5", GetSingleText(Assert.Single(down.Pages[1].Bands.Where(item => item.SourceName == "OrdersData"))));
        Assert.Equal("5", GetSingleText(Assert.Single(down.Pages[1].Bands.Where(item => item.SourceName == "CategoryFooter"))));
        LayoutBand[] secondGroupRows = down.Pages[2].Bands.Where(item => item.SourceName == "OrdersData").ToArray();
        Assert.Equal([0d, 0d, 50d], secondGroupRows.Select(item => item.Bounds.Left).ToArray(), new DoubleArrayComparer(.02));
        Assert.Equal([5d, 10d, 5d], secondGroupRows.Select(item => item.Bounds.Top).ToArray(), new DoubleArrayComparer(.02));
        Assert.Equal("3", GetSingleText(Assert.Single(down.Pages[3].Bands.Where(item => item.SourceName == "CategoryFooter"))));
        Assert.Equal("结束", GetSingleText(Assert.Single(down.Pages[3].Bands.Where(item => item.SourceName == "Summary1"))));

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        output.Position = 0;
        XDocument written = XDocument.Load(output);
        XElement writtenGroup = Assert.Single(written.Descendants("GroupHeaderBand"));
        XElement writtenData = Assert.Single(writtenGroup.Descendants("DataBand"));
        Assert.Equal("2", writtenData.Attribute("Columns.Count")?.Value);
        Assert.Equal("DownThenAcross", writtenData.Attribute("Columns.Layout")?.Value);
        Assert.Single(writtenGroup.Descendants("GroupFooterBand"));
    }

    /// <summary>验证两级分组、主从关系和分栏同时启用时的块布局、汇总、重复组头与 FRX 嵌套写回。</summary>
    [Fact]
    public async Task FrxMultilevelGroupsAndMasterDetailColumnsComposeCorrectly()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-multilevel-master-detail-columns.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        ReportPage page = Assert.Single(report.Pages);
        ReportBand masterBand = Assert.Single(page.Bands.Where(item => item.Name == "MasterData"));
        ReportBand detailBand = Assert.Single(page.Bands.Where(item => item.Name == "DetailData"));
        Assert.Equal("MasterData", detailBand.ParentBandName);

        ReportLayoutDocument across = await LayoutAsync(report, CreateMultilevelMasterDetailContext());
        Assert.Single(across.Pages);
        Assert.Equal([0d, 34d], Bands(across.Pages[0], "RegionHeader").Select(item => item.Bounds.Top).ToArray(), new DoubleArrayComparer(.02));
        Assert.Equal([3d, 17d, 37d], Bands(across.Pages[0], "CategoryHeader").Select(item => item.Bounds.Top).ToArray(), new DoubleArrayComparer(.02));
        LayoutBand[] masters = Bands(across.Pages[0], "MasterData");
        Assert.Equal([0d, 50d, 0d, 0d], masters.Select(item => item.Bounds.Left).ToArray(), new DoubleArrayComparer(.02));
        Assert.Equal([6d, 6d, 20d, 40d], masters.Select(item => item.Bounds.Top).ToArray(), new DoubleArrayComparer(.02));
        Assert.Equal(["M1", "M2", "M3", "M4"], masters.Select(GetSingleText).ToArray());
        LayoutBand[] details = Bands(across.Pages[0], "DetailData");
        Assert.Equal([0d, 0d, 50d, 0d, 0d, 0d], details.Select(item => item.Bounds.Left).ToArray(), new DoubleArrayComparer(.02));
        Assert.Equal([10d, 12d, 10d, 24d, 26d, 44d], details.Select(item => item.Bounds.Top).ToArray(), new DoubleArrayComparer(.02));
        Assert.Equal(["D11", "D12", "D21", "D31", "D32", "D41"], details.Select(GetSingleText).ToArray());
        Assert.Equal(["2", "1", "1"], Bands(across.Pages[0], "CategoryFooter").Select(GetSingleText).ToArray());
        Assert.Equal(["3", "1"], Bands(across.Pages[0], "RegionFooter").Select(GetSingleText).ToArray());
        Assert.InRange(Assert.Single(Bands(across.Pages[0], "Summary1")).Bounds.Top, 51.98, 52.02);

        masterBand.ColumnLayout = DataBandColumnLayout.DownThenAcross;
        page.Settings.Height = 18;
        ReportLayoutDocument down = await LayoutAsync(report, CreateMultilevelMasterDetailContext());
        Assert.Equal(5, down.Pages.Count);
        LayoutBand[] firstPageMasters = Bands(down.Pages[0], "MasterData");
        Assert.Equal([0d, 50d], firstPageMasters.Select(item => item.Bounds.Left).ToArray(), new DoubleArrayComparer(.02));
        Assert.Equal([6d, 6d], firstPageMasters.Select(item => item.Bounds.Top).ToArray(), new DoubleArrayComparer(.02));
        Assert.Equal(["R1", "C2"], [GetSingleText(Assert.Single(Bands(down.Pages[1], "RegionHeader"))), GetSingleText(Assert.Single(Bands(down.Pages[1], "CategoryHeader")))]);
        Assert.Equal("M3", GetSingleText(Assert.Single(Bands(down.Pages[1], "MasterData"))));
        Assert.Equal(["R1"], Bands(down.Pages[2], "RegionHeader").Select(GetSingleText).ToArray());
        Assert.Equal("3", GetSingleText(Assert.Single(Bands(down.Pages[2], "RegionFooter"))));
        Assert.Equal(["R2", "C1"], [GetSingleText(Assert.Single(Bands(down.Pages[3], "RegionHeader"))), GetSingleText(Assert.Single(Bands(down.Pages[3], "CategoryHeader")))]);
        Assert.Equal("M4", GetSingleText(Assert.Single(Bands(down.Pages[3], "MasterData"))));
        Assert.Equal("1", GetSingleText(Assert.Single(Bands(down.Pages[3], "RegionFooter"))));
        Assert.Equal("结束", GetSingleText(Assert.Single(Bands(down.Pages[4], "Summary1"))));

        ReportDocument keepReport;
        await using (FileStream keepInput = File.OpenRead(samplePath))
        {
            keepReport = await serializer.ReadAsync(keepInput, new ReportLoadOptions());
        }
        ReportPage keepPage = Assert.Single(keepReport.Pages);
        keepPage.Settings.Height = 20;
        keepPage.Bands.Insert(0, new ReportBand { Name = "Filler", Kind = ReportBandKind.ReportTitle, Height = 10 });
        ReportLayoutDocument kept = await LayoutAsync(keepReport, CreateMultilevelMasterDetailContext());
        // 外层 R1 组高于一整页，完整 KeepTogether 不可实现时必须自然分页，不能制造只含填充带的空白正文页。
        Assert.Single(Bands(kept.Pages[0], "RegionHeader"));
        Assert.Equal(4, kept.Pages.Sum(item => Bands(item, "MasterData").Length));
        Assert.DoesNotContain(kept.Pages, item => item.Bands.All(band => band.Kind is ReportBandKind.PageHeader or ReportBandKind.PageFooter));

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        output.Position = 0;
        XDocument written = XDocument.Load(output);
        XElement region = Assert.Single(written.Descendants("GroupHeaderBand").Where(item => (string?)item.Attribute("Name") == "RegionHeader"));
        XElement category = Assert.Single(region.Elements("GroupHeaderBand"));
        XElement writtenMaster = Assert.Single(category.Elements("DataBand"));
        Assert.Single(writtenMaster.Elements("DataBand"));
        Assert.Single(category.Elements("GroupFooterBand"));
        Assert.Single(region.Elements("GroupFooterBand"));
    }

    /// <summary>验证 CanGrow 文本的运行时高度参与整个主从列块预分页，避免按模板高度误放到已满栏。</summary>
    [Fact]
    public async Task FrxCanGrowMasterDetailBlockUsesMeasuredHeightBeforeChangingColumn()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-cangrow-columns.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        ReportBand masterBand = Assert.Single(Assert.Single(report.Pages).Bands.Where(item => item.Name == "MasterData"));
        TextObject text = Assert.IsType<TextObject>(Assert.Single(masterBand.Components));
        Assert.True(text.CanGrow);

        ReportExecutionContext context = new();
        context.SetTable(new ReportDataTable("Masters",
        [
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 1, ["Name"] = "短文本" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 2, ["Name"] = new string('长', 48) }),
        ]));
        context.SetTable(new ReportDataTable("Details",
        [
            new ReportDataRow(new Dictionary<string, object?> { ["MasterId"] = 1, ["Name"] = "短明细" }),
            new ReportDataRow(new Dictionary<string, object?> { ["MasterId"] = 2, ["Name"] = "长明细" }),
        ]));

        ReportLayoutPage page = Assert.Single((await LayoutAsync(report, context)).Pages);
        LayoutBand[] masters = Bands(page, "MasterData");
        Assert.Equal([0d, 50d], masters.Select(item => item.Bounds.Left).ToArray(), new DoubleArrayComparer(.02));
        Assert.InRange(masters[0].Bounds.Height, 4.22, 4.25);
        Assert.InRange(masters[1].Bounds.Height, 16.91, 16.95);
        LayoutBand[] details = Bands(page, "DetailData");
        Assert.Equal([0d, 50d], details.Select(item => item.Bounds.Left).ToArray(), new DoubleArrayComparer(.02));
        Assert.InRange(details[0].Bounds.Top, 4.22, 4.25);
        Assert.InRange(details[1].Bounds.Top, 16.91, 16.95);

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        output.Position = 0;
        XElement writtenText = Assert.Single(XDocument.Load(output).Descendants("TextObject").Where(item => (string?)item.Attribute("Name") == "MasterText"));
        Assert.Equal("true", writtenText.Attribute("CanGrow")?.Value, ignoreCase: true);
    }

    /// <summary>验证 CanShrink 按最终字体缩短文本组件，同时保留报表带声明的最小高度。</summary>
    [Fact]
    public async Task TextCanShrinkWithoutCollapsingBandMinimumHeight()
    {
        ReportDocument report = new();
        ReportPage page = new() { Settings = new PageSettings { Width = 100, Height = 50, LeftMargin = 0, RightMargin = 0, TopMargin = 0, BottomMargin = 0 } };
        ReportBand band = new() { Name = "ShrinkBand", Kind = ReportBandKind.Data, Height = 12 };
        band.Components.Add(new TextObject { Name = "ShrinkText", Text = "短", Width = 40, Height = 10, FontSize = 10, CanShrink = true });
        page.Bands.Add(band);
        report.Pages.Add(page);

        LayoutBand layoutBand = Assert.Single(Assert.Single((await LayoutAsync(report, new ReportExecutionContext())).Pages).Bands);
        Assert.Equal(12, layoutBand.Bounds.Height);
        Assert.InRange(Assert.Single(layoutBand.Components).Bounds.Height, 4.22, 4.25);
    }

    /// <summary>验证 PrintOnBottom 将汇总带贴靠正文底部、避开页脚，并在正文占满时换页后继续贴底。</summary>
    [Fact]
    public async Task FrxPrintOnBottomAnchorsBandAndStartsNewPageWhenRequired()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-print-on-bottom.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        ReportPage sourcePage = Assert.Single(report.Pages);
        ReportBand summary = Assert.Single(sourcePage.Bands.Where(item => item.Name == "Summary1"));
        ReportBand rows = Assert.Single(sourcePage.Bands.Where(item => item.Name == "Rows"));
        Assert.True(summary.PrintOnBottom);

        ReportLayoutDocument fitting = await LayoutAsync(report, new ReportExecutionContext());
        ReportLayoutPage fittingPage = Assert.Single(fitting.Pages);
        Assert.Equal([19d, 26d], Bands(fittingPage, "Rows").Select(item => item.Bounds.Top).ToArray(), new DoubleArrayComparer(.02));
        Assert.InRange(Assert.Single(Bands(fittingPage, "Summary1")).Bounds.Top, 34.98, 35.02);
        Assert.InRange(Assert.Single(Bands(fittingPage, "PageFooter1")).Bounds.Top, 39.98, 40.02);

        rows.RowCount = 3;
        ReportLayoutDocument overflowing = await LayoutAsync(report, new ReportExecutionContext());
        Assert.Equal(2, overflowing.Pages.Count);
        Assert.Empty(Bands(overflowing.Pages[0], "Summary1"));
        Assert.Single(Bands(overflowing.Pages[1], "PageHeader1"));
        Assert.InRange(Assert.Single(Bands(overflowing.Pages[1], "Summary1")).Bounds.Top, 34.98, 35.02);
        Assert.InRange(Assert.Single(Bands(overflowing.Pages[1], "PageFooter1")).Bounds.Top, 39.98, 40.02);

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        output.Position = 0;
        XElement writtenSummary = Assert.Single(XDocument.Load(output).Descendants("ReportSummaryBand"));
        Assert.Equal("true", writtenSummary.Attribute("PrintOnBottom")?.Value, ignoreCase: true);
        output.Position = 0;
        ReportBand roundTripped = Assert.Single(Assert.Single((await serializer.ReadAsync(output, new ReportLoadOptions())).Pages).Bands.Where(item => item.Name == "Summary1"));
        Assert.True(roundTripped.PrintOnBottom);
    }

    /// <summary>验证 KeepDetail 按动态主从块高度提前分页，并在关闭后允许明细自然跨页。</summary>
    [Fact]
    public async Task FrxKeepDetailKeepsMasterAndAllDetailsOnOnePage()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-keep-detail.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        ReportPage sourcePage = Assert.Single(report.Pages);
        ReportBand master = Assert.Single(sourcePage.Bands.Where(item => item.Name == "MasterData"));
        Assert.True(master.KeepDetail);

        ReportExecutionContext context = new();
        context.SetTable(new ReportDataTable("Masters",
        [
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 1, ["Name"] = "主一" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 2, ["Name"] = "主二" }),
        ]));
        context.SetTable(new ReportDataTable("Details",
        [
            new ReportDataRow(new Dictionary<string, object?> { ["MasterId"] = 1, ["Name"] = "明细 1A" }),
            new ReportDataRow(new Dictionary<string, object?> { ["MasterId"] = 1, ["Name"] = "明细 1B" }),
            new ReportDataRow(new Dictionary<string, object?> { ["MasterId"] = 2, ["Name"] = "明细 2A" }),
            new ReportDataRow(new Dictionary<string, object?> { ["MasterId"] = 2, ["Name"] = "明细 2B" }),
        ]));

        ReportLayoutDocument kept = await LayoutAsync(report, context);
        Assert.Equal(2, kept.Pages.Count);
        Assert.Equal(["主一"], Bands(kept.Pages[0], "MasterData").Select(GetSingleText).ToArray());
        Assert.Equal(["明细 1A", "明细 1B"], Bands(kept.Pages[0], "DetailData").Select(GetSingleText).ToArray());
        Assert.Equal(["主二"], Bands(kept.Pages[1], "MasterData").Select(GetSingleText).ToArray());
        Assert.Equal(["明细 2A", "明细 2B"], Bands(kept.Pages[1], "DetailData").Select(GetSingleText).ToArray());
        Assert.All(kept.Pages, page => Assert.Single(Bands(page, "PageFooter1")));

        master.KeepDetail = false;
        ReportLayoutDocument split = await LayoutAsync(report, context);
        Assert.Equal(2, split.Pages.Count);
        Assert.Equal(["主一", "主二"], Bands(split.Pages[0], "MasterData").Select(GetSingleText).ToArray());
        Assert.Equal(["明细 1A", "明细 1B", "明细 2A"], Bands(split.Pages[0], "DetailData").Select(GetSingleText).ToArray());
        Assert.Equal(["明细 2B"], Bands(split.Pages[1], "DetailData").Select(GetSingleText).ToArray());

        master.KeepDetail = true;
        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        output.Position = 0;
        XElement writtenMaster = Assert.Single(XDocument.Load(output).Descendants("DataBand").Where(item => item.Attribute("Name")?.Value == "MasterData"));
        Assert.Equal("true", writtenMaster.Attribute("KeepDetail")?.Value, ignoreCase: true);
        output.Position = 0;
        ReportBand roundTripped = Assert.Single(Assert.Single((await serializer.ReadAsync(output, new ReportLoadOptions())).Pages).Bands.Where(item => item.Name == "MasterData"));
        Assert.True(roundTripped.KeepDetail);
    }

    /// <summary>验证 KeepWithData 会把组尾与最后一条数据一起换页，关闭后则允许产生悬空组尾。</summary>
    [Fact]
    public async Task FrxKeepWithDataPreventsHangingGroupFooter()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-keep-with-data.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        ReportPage sourcePage = Assert.Single(report.Pages);
        ReportBand header = Assert.Single(sourcePage.Bands.Where(item => item.Name == "CategoryHeader"));
        ReportBand footer = Assert.Single(sourcePage.Bands.Where(item => item.Name == "CategoryFooter"));
        Assert.True(header.KeepWithData);
        Assert.True(footer.KeepWithData);

        ReportExecutionContext context = new();
        context.SetTable(new ReportDataTable("Orders",
        [
            new ReportDataRow(new Dictionary<string, object?> { ["Category"] = "A", ["Name"] = "A1" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Category"] = "A", ["Name"] = "A2" }),
        ]));

        ReportLayoutDocument kept = await LayoutAsync(report, context);
        Assert.Equal(2, kept.Pages.Count);
        Assert.Equal(["A1"], Bands(kept.Pages[0], "OrderData").Select(GetSingleText).ToArray());
        Assert.Equal(["A2"], Bands(kept.Pages[1], "OrderData").Select(GetSingleText).ToArray());
        Assert.Empty(Bands(kept.Pages[0], "CategoryFooter"));
        Assert.Single(Bands(kept.Pages[1], "CategoryFooter"));

        footer.KeepWithData = false;
        ReportLayoutDocument hanging = await LayoutAsync(report, context);
        Assert.Equal(2, hanging.Pages.Count);
        Assert.Equal(["A1", "A2"], Bands(hanging.Pages[0], "OrderData").Select(GetSingleText).ToArray());
        Assert.Empty(Bands(hanging.Pages[1], "OrderData"));
        Assert.Single(Bands(hanging.Pages[1], "CategoryFooter"));

        footer.KeepWithData = true;
        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        output.Position = 0;
        XDocument written = XDocument.Load(output);
        Assert.Equal("true", Assert.Single(written.Descendants("GroupHeaderBand")).Attribute("KeepWithData")?.Value, ignoreCase: true);
        Assert.Equal("true", Assert.Single(written.Descendants("GroupFooterBand")).Attribute("KeepWithData")?.Value, ignoreCase: true);
        output.Position = 0;
        ReportDocument roundTripped = await serializer.ReadAsync(output, new ReportLoadOptions());
        Assert.All(Assert.Single(roundTripped.Pages).Bands.Where(item => item.Kind is ReportBandKind.GroupHeader or ReportBandKind.GroupFooter), item => Assert.True(item.KeepWithData));
    }

    /// <summary>验证 GroupHeader KeepTogether 按完整组动态高度换页，而不是只保留组头与第一条数据。</summary>
    [Fact]
    public async Task FrxGroupKeepTogetherMovesTheEntireFittingGroupToNextPage()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-group-keep-together.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        ReportBand header = Assert.Single(Assert.Single(report.Pages).Bands.Where(item => item.Name == "CategoryHeader"));
        Assert.True(header.KeepTogether);

        ReportExecutionContext context = new();
        context.SetTable(new ReportDataTable("Orders",
        [
            new ReportDataRow(new Dictionary<string, object?> { ["Category"] = "A", ["Name"] = "A1" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Category"] = "B", ["Name"] = "B1" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Category"] = "B", ["Name"] = "B2" }),
        ]));

        ReportLayoutDocument kept = await LayoutAsync(report, context);
        Assert.Equal(2, kept.Pages.Count);
        Assert.Equal(["A1"], Bands(kept.Pages[0], "OrderData").Select(GetSingleText).ToArray());
        Assert.Equal(["B1", "B2"], Bands(kept.Pages[1], "OrderData").Select(GetSingleText).ToArray());
        Assert.Equal("B", GetSingleText(Assert.Single(Bands(kept.Pages[1], "CategoryHeader"))));
        Assert.Equal("共 2 条", GetSingleText(Assert.Single(Bands(kept.Pages[1], "CategoryFooter"))));

        header.KeepTogether = false;
        ReportLayoutDocument split = await LayoutAsync(report, context);
        Assert.Equal(["A1", "B1"], Bands(split.Pages[0], "OrderData").Select(GetSingleText).ToArray());
        Assert.Equal(["B2"], Bands(split.Pages[1], "OrderData").Select(GetSingleText).ToArray());
        Assert.Equal("B", GetSingleText(Assert.Single(Bands(split.Pages[1], "CategoryHeader"))));
        Assert.Equal("共 2 条", GetSingleText(Assert.Single(Bands(split.Pages[1], "CategoryFooter"))));

        header.KeepTogether = true;
        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        output.Position = 0;
        XElement writtenHeader = Assert.Single(XDocument.Load(output).Descendants("GroupHeaderBand"));
        Assert.Equal("true", writtenHeader.Attribute("KeepTogether")?.Value, ignoreCase: true);
    }

    /// <summary>验证 Band CanBreak 利用当前页剩余空间，并只在文本组件自身允许时按完整视觉行拆分。</summary>
    [Fact]
    public async Task FrxBandCanBreakSplitsTextLinesAndMovesNonBreakableObjectsWhole()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-band-can-break.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        ReportPage sourcePage = Assert.Single(report.Pages);
        ReportBand dataBand = Assert.Single(sourcePage.Bands.Where(item => item.Name == "BreakData"));
        TextObject text = Assert.IsType<TextObject>(Assert.Single(dataBand.Components.Where(item => item.Name == "BodyText")));
        Assert.True(dataBand.CanBreak);
        Assert.True(text.CanBreak);

        ReportLayoutDocument broken = await LayoutAsync(report, new ReportExecutionContext());
        Assert.Equal(2, broken.Pages.Count);
        LayoutBand[] parts = broken.Pages.SelectMany(page => Bands(page, "BreakData")).ToArray();
        Assert.Equal(2, parts.Length);
        string[] lines = parts.SelectMany(part => part.Components
                .Where(component => component.SourceName == "BodyText")
                .SelectMany(component => Assert.IsType<TextLayoutContent>(component.Content).Text.Split('\n')))
            .ToArray();
        Assert.Equal(["第一行", "第二行", "第三行", "第四行", "第五行", "第六行"], lines);
        Assert.Empty(parts[0].Components.Where(component => component.SourceName == "SignatureBox"));
        Assert.Single(parts[1].Components.Where(component => component.SourceName == "SignatureBox"));
        Assert.All(broken.Pages, page => Assert.Single(Bands(page, "PageFooter1")));

        text.CanBreak = false;
        ReportLayoutDocument wholeText = await LayoutAsync(report, new ReportExecutionContext());
        Assert.Equal(3, wholeText.Pages.Count);
        Assert.Empty(Bands(wholeText.Pages[0], "BreakData"));
        Assert.Single(Assert.Single(Bands(wholeText.Pages[1], "BreakData")).Components.Where(component => component.SourceName == "BodyText"));
        Assert.Single(Assert.Single(Bands(wholeText.Pages[2], "BreakData")).Components.Where(component => component.SourceName == "SignatureBox"));

        text.CanBreak = true;
        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        output.Position = 0;
        XDocument written = XDocument.Load(output);
        Assert.Equal("true", Assert.Single(written.Descendants("DataBand")).Attribute("CanBreak")?.Value, ignoreCase: true);
        Assert.Equal("true", Assert.Single(written.Descendants("TextObject").Where(item => item.Attribute("Name")?.Value == "BodyText")).Attribute("CanBreak")?.Value, ignoreCase: true);
    }

    /// <summary>验证 RichObject 纯文本按视觉行拆分、HTML 仅按完整顶层块拆分，非法 HTML 保持整块。</summary>
    [Fact]
    public async Task FrxRichTextCanBreakPreservesSafeHtmlBlocksAndFallsBackForInvalidMarkup()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-richtext-can-break.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        ReportBand dataBand = Assert.Single(Assert.Single(report.Pages).Bands.Where(item => item.Name == "RichBreakData"));
        RichTextObject richText = Assert.IsType<RichTextObject>(Assert.Single(dataBand.Components));
        Assert.True(dataBand.CanBreak);
        Assert.True(richText.CanBreak);

        ReportLayoutDocument htmlLayout = await LayoutAsync(report, new ReportExecutionContext());
        LayoutComponent[] htmlParts = htmlLayout.Pages.SelectMany(page => Bands(page, "RichBreakData"))
            .SelectMany(band => band.Components)
            .Where(component => component.SourceName == "RichBody")
            .ToArray();
        Assert.Equal(2, htmlParts.Length);
        string[] htmlContents = htmlParts.Select(component => Assert.IsType<RichTextLayoutContent>(component.Content).Content).ToArray();
        Assert.All(htmlContents, content => XElement.Parse($"<root>{content}</root>"));
        Assert.Equal(["第一段", "第二段", "第三段", "第四段"], htmlContents
            .SelectMany(content => XElement.Parse($"<root>{content}</root>").Elements().Select(element => element.Value))
            .ToArray());

        richText.IsHtml = false;
        richText.Content = "第一行\n第二行\n第三行\n第四行";
        ReportLayoutDocument textLayout = await LayoutAsync(report, new ReportExecutionContext());
        string[] textLines = textLayout.Pages.SelectMany(page => Bands(page, "RichBreakData"))
            .SelectMany(band => band.Components)
            .Where(component => component.SourceName == "RichBody")
            .SelectMany(component => Assert.IsType<RichTextLayoutContent>(component.Content).Content.Split('\n'))
            .ToArray();
        Assert.Equal(["第一行", "第二行", "第三行", "第四行"], textLines);

        richText.IsHtml = true;
        richText.Content = "<p>未闭合<p>仍需整块</p>";
        ReportLayoutDocument invalidHtmlLayout = await LayoutAsync(report, new ReportExecutionContext());
        Assert.Empty(Bands(invalidHtmlLayout.Pages[0], "RichBreakData"));
        LayoutComponent wholeRichText = Assert.Single(invalidHtmlLayout.Pages.Skip(1)
            .SelectMany(page => Bands(page, "RichBreakData"))
            .SelectMany(band => band.Components));
        Assert.Equal(richText.Content, Assert.IsType<RichTextLayoutContent>(wholeRichText.Content).Content);
    }

    /// <summary>验证真实 RichObject RTF 可识别、可安全显示，并在 FRX 写回时保留原始控制字。</summary>
    [Fact]
    public async Task FrxRichObjectRtfIsDetectedRenderedAndRoundTripsLosslessly()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-richtext-rtf.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        RichTextObject richText = Assert.IsType<RichTextObject>(Assert.Single(Assert.Single(Assert.Single(report.Pages).Bands).Components));
        Assert.True(richText.IsRtf);
        Assert.False(richText.IsHtml);

        ReportLayoutDocument layout = await LayoutAsync(report, new ReportExecutionContext());
        RichTextLayoutContent layoutContent = Assert.IsType<RichTextLayoutContent>(Assert.Single(Assert.Single(Assert.Single(layout.Pages).Bands).Components).Content);
        Assert.True(layoutContent.IsRtf);
        Assert.Equal("富文本\nSecond bold italic under\t42", RichTextPlainTextConverter.ToPlainText(layoutContent));
        IReadOnlyList<RichTextLayoutRun> runs = RichTextPlainTextConverter.ParseRtfRuns(layoutContent.Content);
        Assert.Contains(runs, run => run.Text == "bold" && run.Bold);
        Assert.Contains(runs, run => run.Text == "italic" && run.Italic);
        Assert.Contains(runs, run => run.Text == "under" && run.Underline);
        Assert.Contains(runs, run => run.Text == "Second" && run.FontFamily == "Courier New");
        Assert.Contains(runs, run => run.Text.Contains("富文本", StringComparison.Ordinal) && run.FontSize == 12 && run.Foreground == "#0969DA");
        RenderResult htmlResult = await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = layout });
        string html = Encoding.UTF8.GetString(htmlResult.Content);
        Assert.Contains("富文本", html);
        Assert.Contains("Second", html);
        Assert.Contains("bold", html);
        Assert.Contains("font-weight:700", html);
        Assert.Contains("font-style:italic", html);
        Assert.Contains("text-decoration:underline", html);
        Assert.Contains("font-family:'Courier New'", html);
        Assert.Contains("color:#0969DA", html);
        Assert.DoesNotContain(@"\rtf", html, StringComparison.OrdinalIgnoreCase);
        RenderResult pdf = await new PdfReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Pdf });
        Assert.StartsWith("%PDF-1.", Encoding.ASCII.GetString(pdf.Content, 0, 8), StringComparison.Ordinal);
        Assert.True(pdf.Content.Length > 1_000);

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        output.Position = 0;
        string writtenRtf = Assert.Single(XDocument.Load(output).Descendants("RichObject")).Attribute("Text")?.Value ?? string.Empty;
        Assert.Equal(richText.Content, writtenRtf);
        output.Position = 0;
        ReportDocument reloaded = await serializer.ReadAsync(output, new ReportLoadOptions());
        Assert.True(Assert.IsType<RichTextObject>(Assert.Single(Assert.Single(Assert.Single(reloaded.Pages).Bands).Components)).IsRtf);
    }

    /// <summary>验证 RTF 字体表、默认字体、分组恢复和 plain 重置共同生成正确的字符级字体 Run。</summary>
    [Fact]
    public void RtfRunParserPreservesFontTableSwitchesAndGroupState()
    {
        const string rtf = @"{\rtf1\ansi\deff1{\fonttbl{\f0 Arial;}{\f1 Courier New;}}\f1 Default {\f0 Arial} Restored \f0 Switched \plain PlainDefault}";

        IReadOnlyList<RichTextLayoutRun> runs = RichTextPlainTextConverter.ParseRtfRuns(rtf);

        Assert.Contains(runs, run => run.Text.Contains("Default ", StringComparison.Ordinal) && run.FontFamily == "Courier New");
        Assert.Contains(runs, run => run.Text == "Arial" && run.FontFamily == "Arial");
        Assert.Contains(runs, run => run.Text.Contains(" Restored ", StringComparison.Ordinal) && run.FontFamily == "Courier New");
        Assert.Contains(runs, run => run.Text.Contains("Switched", StringComparison.Ordinal) && run.FontFamily == "Arial");
        Assert.Contains(runs, run => run.Text.Contains("PlainDefault", StringComparison.Ordinal) && run.FontFamily == "Courier New");
    }

    /// <summary>验证 RichObject 商业属性不仅可往返，而且会影响表达式格式、图片位置和分页元数据。</summary>
    [Fact]
    public async Task FrxRichObjectCommercialPropertiesAffectRuntimeAndRoundTrip()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-richtext-commercial.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        RichTextObject richText = Assert.IsType<RichTextObject>(Assert.Single(Assert.Single(Assert.Single(report.Pages).Bands).Components));
        Assert.True(richText.IsRtf);
        Assert.True(richText.OldBreakStyle);
        Assert.True(richText.ConvertRichText);
        Assert.True(richText.KeepExpressionFormat);
        Assert.True(richText.PicturesInParagraph);

        ReportExecutionContext context = new();
        context.SetTable(new ReportDataTable("Employees",
        [
            new ReportDataRow(new Dictionary<string, object?> { ["Name"] = "张{三}\\A" }),
        ]));
        ReportLayoutDocument layout = await LayoutAsync(report, context);
        RichTextLayoutContent content = Assert.IsType<RichTextLayoutContent>(Assert.Single(Assert.Single(Assert.Single(layout.Pages).Bands).Components).Content);
        Assert.True(content.OldBreakStyle);
        Assert.Contains("张{三}\\A", RichTextPlainTextConverter.ToPlainText(content), StringComparison.Ordinal);
        Assert.Contains("[图片]", RichTextPlainTextConverter.ToPlainText(content), StringComparison.Ordinal);
        Assert.Contains(RichTextPlainTextConverter.ParseRtfRuns(content.Content, true), run => run.Text.Contains("张{三}\\A", StringComparison.Ordinal) && run.Bold);

        richText.KeepExpressionFormat = false;
        ReportLayoutDocument resetFormatLayout = await LayoutAsync(report, context);
        RichTextLayoutContent resetContent = Assert.IsType<RichTextLayoutContent>(Assert.Single(Assert.Single(Assert.Single(resetFormatLayout.Pages).Bands).Components).Content);
        Assert.Contains(RichTextPlainTextConverter.ParseRtfRuns(resetContent.Content, true), run => run.Text.Contains("张{三}\\A", StringComparison.Ordinal) && !run.Bold);

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        output.Position = 0;
        XElement written = Assert.Single(XDocument.Load(output).Descendants("RichObject"));
        Assert.Equal("true", written.Attribute("OldBreakStyle")?.Value, ignoreCase: true);
        Assert.Equal("true", written.Attribute("ConvertRichText")?.Value, ignoreCase: true);
        Assert.Equal("false", written.Attribute("KeepExpressionFormat")?.Value, ignoreCase: true);
        Assert.Equal("true", written.Attribute("PicturesInParagraph")?.Value, ignoreCase: true);
    }

    /// <summary>验证关闭 ConvertRichText 后输出安全纯文本，而不是泄漏 RTF 控制字。</summary>
    [Fact]
    public async Task RichObjectConvertRichTextFalseUsesSafePlainText()
    {
        RichTextLayoutContent content = new()
        {
            Content = @"{\rtf1\ansi \b 粗体\b0 {\pict\pngblip 00}}",
            IsRtf = true,
            ConvertRichText = false,
            PicturesInParagraph = true,
        };
        ReportLayoutDocument layout = new()
        {
            Pages =
            {
                new ReportLayoutPage
                {
                    Width = 210,
                    Height = 297,
                    Bands = { new LayoutBand { Components = { new LayoutComponent { Bounds = new LayoutRectangle(0, 0, 40, 10), Content = content } } } },
                },
            },
        };

        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = layout })).Content);
        Assert.Contains("粗体", html, StringComparison.Ordinal);
        Assert.Contains("[图片]", html, StringComparison.Ordinal);
        Assert.DoesNotContain(@"\rtf", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("font-weight:700", html, StringComparison.Ordinal);
    }

    /// <summary>验证 ResetPageNumber 重置逻辑页码，同时 Page# 保持布局文档中的绝对页序。</summary>
    [Fact]
    public async Task FrxResetPageNumberRestartsLogicalPageForEachGroup()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-reset-page-number.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        ReportBand header = Assert.Single(Assert.Single(report.Pages).Bands.Where(item => item.Name == "CategoryHeader"));
        Assert.True(header.StartNewPage);
        Assert.True(header.ResetPageNumber);

        ReportExecutionContext context = new();
        context.SetTable(new ReportDataTable("Orders",
        [
            new ReportDataRow(new Dictionary<string, object?> { ["Category"] = "A", ["Name"] = "A1" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Category"] = "B", ["Name"] = "B1" }),
        ]));
        ReportLayoutDocument reset = await LayoutAsync(report, context);
        Assert.Equal(2, reset.Pages.Count);
        Assert.Equal([1, 2], reset.Pages.Select(page => page.PageNumber).ToArray());
        Assert.Equal([1, 1], reset.Pages.Select(page => page.LogicalPageNumber).ToArray());
        Assert.Equal(["逻辑 1 / 绝对 1 / 总 2 / Page 1 of 2", "逻辑 1 / 绝对 2 / 总 2 / Page 1 of 2"], reset.Pages.Select(page => GetSingleText(Assert.Single(Bands(page, "PageHeader1")))).ToArray());
        Assert.Equal(["分组 A，Page 1", "分组 B，Page 1"], reset.Pages.Select(page => GetSingleText(Assert.Single(Bands(page, "CategoryHeader")))).ToArray());

        header.ResetPageNumber = false;
        ReportLayoutDocument continuous = await LayoutAsync(report, context);
        Assert.Equal([1, 2], continuous.Pages.Select(page => page.LogicalPageNumber).ToArray());
        Assert.Equal(["逻辑 1 / 绝对 1 / 总 2 / Page 1 of 2", "逻辑 2 / 绝对 2 / 总 2 / Page 2 of 2"], continuous.Pages.Select(page => GetSingleText(Assert.Single(Bands(page, "PageHeader1")))).ToArray());

        header.ResetPageNumber = true;
        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        output.Position = 0;
        XElement writtenHeader = Assert.Single(XDocument.Load(output).Descendants("GroupHeaderBand"));
        Assert.Equal("true", writtenHeader.Attribute("ResetPageNumber")?.Value, ignoreCase: true);
        output.Position = 0;
        ReportBand roundTripped = Assert.Single(Assert.Single((await serializer.ReadAsync(output, new ReportLoadOptions())).Pages).Bands.Where(item => item.Name == "CategoryHeader"));
        Assert.True(roundTripped.ResetPageNumber);
    }

    /// <summary>创建三条主记录及 2、1、2 条从记录的关系布局上下文。</summary>
    private static ReportExecutionContext CreateMasterDetailContext()
    {
        ReportExecutionContext context = new();
        context.SetTable(new ReportDataTable("Masters",
        [
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 1, ["Name"] = "主一" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 2, ["Name"] = "主二" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 3, ["Name"] = "主三" }),
        ]));
        context.SetTable(new ReportDataTable("Details",
        [
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 11, ["MasterId"] = 1, ["Name"] = "明细 A" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 12, ["MasterId"] = 1, ["Name"] = "明细 B" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 21, ["MasterId"] = 2, ["Name"] = "明细 C" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 31, ["MasterId"] = 3, ["Name"] = "明细 D" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 32, ["MasterId"] = 3, ["Name"] = "明细 E" }),
        ]));
        return context;
    }

    /// <summary>创建五个 A 组记录和三个 B 组记录，用于验证分组边界及重复组头重置列流。</summary>
    private static ReportExecutionContext CreateGroupedColumnsContext()
    {
        ReportExecutionContext context = new();
        context.SetTable(new ReportDataTable("Orders",
        [
            new ReportDataRow(new Dictionary<string, object?> { ["Category"] = "A", ["Name"] = "A1" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Category"] = "A", ["Name"] = "A2" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Category"] = "A", ["Name"] = "A3" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Category"] = "A", ["Name"] = "A4" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Category"] = "A", ["Name"] = "A5" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Category"] = "B", ["Name"] = "B1" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Category"] = "B", ["Name"] = "B2" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Category"] = "B", ["Name"] = "B3" }),
        ]));
        return context;
    }

    /// <summary>创建跨两个地区和三个分类的主从数据，用于多级分组组合回归。</summary>
    private static ReportExecutionContext CreateMultilevelMasterDetailContext()
    {
        ReportExecutionContext context = new();
        context.SetTable(new ReportDataTable("Masters",
        [
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 1, ["Region"] = "R1", ["Category"] = "C1", ["Name"] = "M1" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 2, ["Region"] = "R1", ["Category"] = "C1", ["Name"] = "M2" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 3, ["Region"] = "R1", ["Category"] = "C2", ["Name"] = "M3" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 4, ["Region"] = "R2", ["Category"] = "C1", ["Name"] = "M4" }),
        ]));
        context.SetTable(new ReportDataTable("Details",
        [
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 11, ["MasterId"] = 1, ["Name"] = "D11" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 12, ["MasterId"] = 1, ["Name"] = "D12" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 21, ["MasterId"] = 2, ["Name"] = "D21" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 31, ["MasterId"] = 3, ["Name"] = "D31" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 32, ["MasterId"] = 3, ["Name"] = "D32" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 41, ["MasterId"] = 4, ["Name"] = "D41" }),
        ]));
        return context;
    }

    /// <summary>按源 Band 名称读取页面中的全部布局结果。</summary>
    private static LayoutBand[] Bands(ReportLayoutPage page, string sourceName) => page.Bands.Where(item => item.SourceName == sourceName).ToArray();

    /// <summary>读取只含一个文本组件的布局带内容，简化主从数据上下文断言。</summary>
    private static string GetSingleText(LayoutBand band) => Assert.IsType<TextLayoutContent>(Assert.Single(band.Components).Content).Text;

    /// <summary>为毫米坐标数组提供允许浮点换算误差的比较器。</summary>
    private sealed class DoubleArrayComparer(double tolerance) : IEqualityComparer<double>
    {
        /// <inheritdoc />
        public bool Equals(double x, double y) => Math.Abs(x - y) <= tolerance;

        /// <inheritdoc />
        public int GetHashCode(double obj) => 0;
    }
    /// <summary>创建用于排序、过滤回归的数据行。</summary>
    private static ReportDataRow Row(int id, decimal amount) => new(new Dictionary<string, object?> { ["Id"] = id, ["Amount"] = amount });

    /// <summary>使用统一表达式求值器执行布局。</summary>
    private static Task<ReportLayoutDocument> LayoutAsync(ReportDocument report, ReportExecutionContext context)
    {
        BasicReportExpressionEvaluator evaluator = new();
        return new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = context,
            EvaluateExpression = (expression, executionContext) => evaluator.Evaluate(expression, new ExpressionEvaluationOptions { ExecutionContext = executionContext }),
        });
    }
}
