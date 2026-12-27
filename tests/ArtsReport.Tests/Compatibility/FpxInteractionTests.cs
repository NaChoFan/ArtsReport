using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Layout.Output;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Compatibility;

/// <summary>检验准备文件中的输出限制、静态导航和有界大纲，不依赖模板、业务数据或网络。</summary>
public sealed class FpxInteractionTests
{
    /// <summary>反复追加会重定位本批链接和两级目录。旧页面、水印、逻辑页序、既有链接及模板原值均应保留。</summary>
    /// <returns>三次独立准备及合并后的状态检查任务。</returns>
    [Fact]
    public async Task AppendingShiftsOnlyNewPageLinksAndPreservesWatermarks()
    {
        using Report report = await Report.FromStringAsync("""{"name":"追加","pages":[{"name":"P"}]}""");
        var page = report.Document.Pages[0];
        page.OutlineExpression = "\"目录\"";
        page.Watermark = new ReportWatermark { Enabled = true, Text = "第一批" };
        var link = new ReportHyperlink { Kind = ReportHyperlinkKind.PageNumber, Value = "1" };
        page.Bands = [new ReportBand
        {
            Name = "Title", Kind = ReportBandKind.ReportTitle, Height = 40,
            Components = [new ContainerObject
            {
                Name = "Box", Width = 90, Height = 30,
                Components =
                [
                    new TextObject { Name = "Local", Width = 40, Height = 10, Text = "当前批次", Hyperlink = link, OutlineExpression = "\"子项\"" },
                    new TextObject { Name = "Key", Width = 40, Height = 10, Top = 12, Text = "书签", Hyperlink = new ReportHyperlink { Kind = ReportHyperlinkKind.Bookmark, Value = "1" } },
                ],
            }],
        }];
        ReportLayoutDocument first = await report.PrepareAsync();
        page.Watermark.Text = "第二批";
        ReportLayoutDocument second = await report.PrepareAsync(true);
        page.Watermark.Text = "第三批";
        ReportLayoutDocument third = await report.PrepareAsync(true);
        Assert.Equal(new[] { "第一批", "第二批", "第三批" }, third.Pages.Select(p => p.Watermark?.Text));
        Assert.Equal(new[] { 1, 2, 3 }, third.Outlines.Select(o => o.PageNumber));
        Assert.Equal(new[] { 1, 2, 3 }, third.Outlines.Select(o => Assert.Single(o.Children).PageNumber));
        Assert.All(third.Pages, p => Assert.Equal(1, p.LogicalPageNumber));
        Assert.NotSame(first.Pages[0], second.Pages[0]);
        Assert.Single(first.Outlines);
        Assert.Equal(2, second.Outlines.Count);
        Assert.Equal("1", link.Value);
        foreach (ReportLayoutPage item in third.Pages)
        {
            var content = Assert.IsType<ContainerLayoutContent>(item.Bands.Single().Components.Single().Content);
            Assert.Equal(item.PageNumber.ToString(System.Globalization.CultureInfo.InvariantCulture), content.Components[0].HyperlinkValue);
            Assert.Equal("1", content.Components[1].HyperlinkValue);
        }
    }

    /// <summary>水印独立触发版本七，跨页共用相同静态 PNG，保持原文与两个独立层级。</summary>
    /// <returns>资源去重和水印回读的任务。</returns>
    [Fact]
    public async Task WatermarkAlonePreservesOneSharedImage()
    {
        const string png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";
        var layout = Layout();
        layout.Pages.Add(new ReportLayoutPage { Width = 100, Height = 120, PageNumber = 2 });
        foreach (ReportLayoutPage page in layout.Pages)
            page.Watermark = new LayoutWatermark
            {
                Text = "[只读] & 归档", TextColor = "#80112233", TextRotation = WatermarkTextRotation.Vertical,
                ImageBase64 = png, ImageSize = WatermarkImageSize.Stretch, ImageTransparency = 0.35,
                ShowTextOnTop = false, ShowImageOnTop = true,
            };
        using var stream = new MemoryStream();
        await new FpxPreparedLayoutWriter().WriteAsync(stream, layout, "水印");
        stream.Position = 0;
        var restored = await new FpxPreparedLayoutReader().ReadAsync(stream);
        Assert.Equal("7", (string?)restored.Source.SourceXml.Root!.Attribute("ArtsReport.SnapshotVersion"));
        Assert.Single(restored.Source.SourceXml.Root.Element("blobstore")!.Elements());
        Assert.True(restored.PictureResourcesMapped);
        Assert.All(restored.Layout.Pages, page =>
        {
            var watermark = Assert.IsType<LayoutWatermark>(page.Watermark);
            Assert.Equal("[只读] & 归档", watermark.Text);
            Assert.Equal("#80112233", watermark.TextColor);
            Assert.Equal(WatermarkTextRotation.Vertical, watermark.TextRotation);
            Assert.False(watermark.ShowTextOnTop);
            Assert.True(watermark.ShowImageOnTop);
            Assert.Equal(png, watermark.ImageBase64);
            Assert.Equal(WatermarkImageSize.Stretch, watermark.ImageSize);
            Assert.Equal(0.35, watermark.ImageTransparency);
        });
        Assert.Same(restored.Layout.Pages[0].Watermark!.ImageBase64, restored.Layout.Pages[1].Watermark!.ImageBase64);
    }

    /// <summary>水印只能引用已验证的本地 PNG，拒绝重复节点、外部来源及无效样式。</summary>
    /// <param name="content">含错误的页面水印声明。</param>
    /// <returns>带原始位置诊断的拒绝检查任务。</returns>
    [Theory]
    [InlineData("<ArtsReport.Watermark/><ArtsReport.Watermark/>")]
    [InlineData("<ArtsReport.Watermark ImageIndex='0'/>")]
    [InlineData("<ArtsReport.Watermark ImageLocation='https://example.org/logo'/>")]
    [InlineData("<ArtsReport.Watermark ImageTransparency='1.5'/>")]
    [InlineData("<ArtsReport.Watermark TextRotation='Unknown'/>")]
    [InlineData("<ArtsReport.Watermark TextColor='invalid'/>")]
    public Task RejectInvalidWatermarks(string content) => RejectAsync(
        $"<preparedreport ArtsReport.SnapshotVersion='7'><pages><ReportPage>{content}</ReportPage></pages></preparedreport>");

    /// <summary>重开和再次保存后，版本七的输出限制、两级大纲与链接仍生效，保留此前的前景透明度。</summary>
    /// <param name="compress">测试明文 XML 或 Gzip 输入。</param>
    /// <returns>等待两次保存、重开和实际输出验证的任务。</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreparedNavigationSurvivesReportResave(bool compress)
    {
        ReportLayoutDocument layout = Layout();
        LayoutComponent item = layout.Pages[0].Bands[0].Components[0];
        item.HyperlinkKind = ReportHyperlinkKind.Bookmark;
        item.HyperlinkValue = "首页<&>";
        item.Bookmark = item.HyperlinkValue;
        item.OutlineText = "账单 [标题]";
        item.HyperlinkOpenInNewTab = true;
        item.Foreground = "#80AABBCC";
        item.Exportable = false;
        item.Printable = false;
        layout.Outlines =
        [
            new LayoutOutlineNode
            {
                Text = "页标题",
                Children = [new() { Text = item.OutlineText, Top = 6.25, Bookmark = item.Bookmark, Exportable = false, Printable = false }],
            },
        ];

        using var input = new MemoryStream();
        await new FpxPreparedLayoutWriter().WriteAsync(input, layout, "准备结果", new FpxWriteOptions { Compress = compress }, default);
        input.Position = 0;
        using Report report = new();
        await report.LoadPreparedAsync(input);
        using var again = new MemoryStream();
        await report.SavePreparedAsync(again);
        again.Position = 0;
        var restored = await new FpxPreparedLayoutReader().ReadAsync(again);
        Assert.Equal("7", (string?)restored.Source.SourceXml.Root!.Attribute("ArtsReport.SnapshotVersion"));
        LayoutComponent actual = restored.Layout.Pages[0].Bands[0].Components.Single();
        Assert.False(actual.Exportable);
        Assert.False(actual.Printable);
        Assert.True(actual.HyperlinkOpenInNewTab);
        Assert.Equal(ReportHyperlinkKind.Bookmark, actual.HyperlinkKind);
        Assert.Equal(item.HyperlinkValue, actual.HyperlinkValue);
        Assert.Equal(item.Bookmark, actual.Bookmark);
        Assert.Equal(item.OutlineText, actual.OutlineText);
        Assert.Equal(item.Foreground, actual.Foreground);
        var parent = Assert.Single(restored.Layout.Outlines);
        Assert.Equal("页标题", parent.Text);
        LayoutOutlineNode child = Assert.Single(parent.Children);
        Assert.Equal(item.OutlineText, child.Text);
        Assert.Equal(6.25, child.Top);
        Assert.Equal(item.Bookmark, child.Bookmark);
        Assert.False(child.Printable);
        Assert.False(child.Exportable);

        foreach (RenderPurpose purpose in new[] { RenderPurpose.Export, RenderPurpose.Print })
        {
            var filtered = restored.Layout.ForOutput(purpose, default);
            Assert.Empty(filtered.Pages[0].Bands[0].Components);
            Assert.Empty(Assert.Single(filtered.Outlines).Children);
        }

        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new RenderContext
        {
            LayoutDocument = restored.Layout,
            Purpose = RenderPurpose.Preview,
        })).Content);
        Assert.Contains("href=\"#bookmark-首页&lt;&amp;&gt;\"", html, StringComparison.Ordinal);
        Assert.Contains("target=\"_blank\"", html, StringComparison.Ordinal);
    }

    /// <summary>链接值只是已求值的冻结正文，保存与恢复不把方括号、脚本协议或明细路径当作操作。</summary>
    /// <param name="kind">已定义的跳转类型。</param>
    /// <param name="value">有意包含无效协议、特殊字符、空值或缺省值的目标。</param>
    /// <returns>写出、重开和 HTML 安全检查的任务。</returns>
    [Theory]
    [InlineData(ReportHyperlinkKind.Url, "javascript:alert(1)")]
    [InlineData(ReportHyperlinkKind.PageNumber, "1")]
    [InlineData(ReportHyperlinkKind.Bookmark, "")]
    [InlineData(ReportHyperlinkKind.DetailPage, null)]
    [InlineData(ReportHyperlinkKind.DetailReport, "[名] & C:/other.frx")]
    public async Task LinkDataRemainsInert(ReportHyperlinkKind kind, string? value)
    {
        var layout = Layout();
        LayoutComponent source = layout.Pages[0].Bands[0].Components[0];
        source.HyperlinkKind = kind;
        source.HyperlinkValue = value;
        using var output = new MemoryStream();
        await new FpxPreparedLayoutWriter().WriteAsync(output, layout, "标题");
        output.Position = 0;
        var restored = await new FpxPreparedLayoutReader().ReadAsync(output);
        var component = restored.Layout.Pages[0].Bands[0].Components.Single();
        Assert.Equal(kind, component.HyperlinkKind);
        Assert.Equal(value, component.HyperlinkValue);
        Assert.True(component.Exportable);
        Assert.True(component.Printable);
        var html = await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = restored.Layout });
        Assert.DoesNotContain("javascript:", Encoding.UTF8.GetString(html.Content), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>输出标志和大纲不能被旧版或无版本号的文件夹带；未知版本六保留现有拒绝语义。</summary>
    /// <param name="version">旧版、缺省或尚未定义的版本号。</param>
    /// <returns>读取失败断言的任务。</returns>
    [Theory]
    [InlineData(null)]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData("3")]
    [InlineData("4")]
    [InlineData("5")]
    [InlineData("6")]
    public async Task EarlierVersionsRejectNewMetadata(string? version)
    {
        string attribute = version is null ? "" : $"ArtsReport.SnapshotVersion='{version}'";
        await RejectAsync($"<preparedreport {attribute}><pages><ReportPage><DataBand><TextObject ArtsReport.Printable='false'/></DataBand></ReportPage></pages></preparedreport>");
        await RejectAsync($"<preparedreport {attribute}><pages/><ArtsReport.Outlines/></preparedreport>");
    }

    /// <summary>不接受未定义枚举、数字别名、悬空字段或缺省回退的布尔值。</summary>
    /// <param name="attributes">被破坏的自有属性片段。</param>
    /// <returns>读取失败且包含原始位置诊断的任务。</returns>
    [Theory]
    [InlineData("ArtsReport.HyperlinkKind='1'")]
    [InlineData("ArtsReport.HyperlinkKind='Future'")]
    [InlineData("ArtsReport.HyperlinkValue='https://example.org/'")]
    [InlineData("ArtsReport.HyperlinkOpenInNewTab='true'")]
    [InlineData("ArtsReport.Exportable='unknown'")]
    [InlineData("ArtsReport.Printable='1'")]
    public Task RejectInvalidAttributes(string attributes) => RejectAsync(
        $"<preparedreport ArtsReport.SnapshotVersion='7'><pages><ReportPage><DataBand><TextObject {attributes}/></DataBand></ReportPage></pages></preparedreport>");

    /// <summary>大纲必须有唯一分区、有界物理页和可恢复的属性，不能把未识别的正文映射成空节点。</summary>
    /// <param name="section">未知、重复或含有坏数据的大纲分区。</param>
    /// <returns>读取失败且含诊断的任务。</returns>
    [Theory]
    [InlineData("<ArtsReport.Outlines/><ArtsReport.Outlines/>")]
    [InlineData("<ArtsReport.Outlines><Item Text='T' Top='0' PageNumber='2'/></ArtsReport.Outlines>")]
    [InlineData("<ArtsReport.Outlines><Item Text='T' Top='NaN' PageNumber='1'/></ArtsReport.Outlines>")]
    [InlineData("<ArtsReport.Outlines><Item Text='T' Top='0' PageNumber='1' Future='x'/></ArtsReport.Outlines>")]
    [InlineData("<ArtsReport.Outlines><Item Text='T' Top='0' PageNumber='1' Printable='1'/></ArtsReport.Outlines>")]
    [InlineData("<ArtsReport.Outlines><Item Text='T' PageNumber='1'/></ArtsReport.Outlines>")]
    [InlineData("<ArtsReport.Outlines><Future Text='T' Top='0' PageNumber='1'/></ArtsReport.Outlines>")]
    public Task RejectInvalidOutline(string section) => RejectAsync(
        $"<preparedreport ArtsReport.SnapshotVersion='7'><pages><ReportPage/></pages>{section}</preparedreport>");

    /// <summary>仅大纲也需要新版本，普通组件默认值保持旧协议，循环目录不能突破深度限制或破坏原输出。</summary>
    /// <returns>比较协议版本及失败前流状态的任务。</returns>
    [Fact]
    public async Task OutlineAloneRequiresNewVersionAndHonorsBudget()
    {
        var layout = Layout();
        var writer = new FpxPreparedLayoutWriter();
        using var original = new MemoryStream();
        await writer.WriteAsync(original, layout, "标题");
        original.Position = 0;
        Assert.Equal("2", (string?)XDocument.Load(original).Root!.Attribute("ArtsReport.SnapshotVersion"));
        var node = new LayoutOutlineNode { Text = "目录" };
        layout.Outlines.Add(node);
        using var current = new MemoryStream();
        await writer.WriteAsync(current, layout, "标题");
        current.Position = 0;
        Assert.Equal("7", (string?)XDocument.Load(current).Root!.Attribute("ArtsReport.SnapshotVersion"));
        byte[] before = current.ToArray();
        node.Children.Add(node);
        await Assert.ThrowsAsync<InvalidDataException>(() => writer.WriteAsync(current, layout, "标题"));
        Assert.Equal(before, current.ToArray());
    }

    /// <summary>使用正式布局读取器验证非法快照被拒绝，并检查诊断能定位原始 XML。</summary>
    /// <param name="xml">完整的待拒绝输入，无需文件访问。</param>
    /// <returns>错误类型和行号验证完成的任务。</returns>
    private static async Task RejectAsync(string xml)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedLayoutReader().ReadAsync(input));
        Assert.Equal(1, error.Data["FpxLineNumber"]);
    }

    /// <summary>构建仅含一个普通文本组件的单页布局，方便区分新增字段和原有快照版本。</summary>
    /// <returns>可独立修改、无数据连接的物理页面。</returns>
    private static ReportLayoutDocument Layout() => new()
    {
        Pages = [new ReportLayoutPage
        {
            PageNumber = 1, LogicalPageNumber = 1, Width = 110, Height = 160,
            Bands = [new LayoutBand
            {
                Kind = ReportBandKind.Data, Bounds = new(0, 0, 90, 20),
                Components = [new LayoutComponent
                {
                    SourceName = "Bill", ComponentKind = nameof(TextObject), Bounds = new(5, 6.25, 40, 10),
                    Content = new TextLayoutContent { Text = "实际账单" },
                }],
            }],
        }],
    };
}
