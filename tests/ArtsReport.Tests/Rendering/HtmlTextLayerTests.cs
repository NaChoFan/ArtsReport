using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Rendering;

/// <summary>验证HTML文字布局层与组件固定外观分离，保留两轴对齐及安全文字。</summary>
public sealed class HtmlTextLayerTests
{
    /// <summary>固定FRX直接/往返后文字Angle到达独立视口，背景与全框仍归固定组件。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task FrxAppearanceKeepsFrameUnrotated(bool roundTrip)
    {
        await using FileStream input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-text-box-appearance.frx"));
        FrxReportTemplateSerializer serializer = new();
        ReportDocument report = await serializer.ReadAsync(input, new());
        if (roundTrip)
        {
            using MemoryStream saved = new();
            await serializer.WriteAsync(report, saved, new());
            saved.Position = 0;
            report = await serializer.ReadAsync(saved, new());
        }
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        var result = await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout });
        string html = Encoding.UTF8.GetString(result.Content);
        XElement outer = Assert.Single(Regex.Matches(html, ComponentPattern, RegexOptions.Singleline).Select(match => XElement.Parse(match.Value)).Where(element => element.Value == "旋转全框"));
        string frame = (string)outer.Attribute("style")!;
        Assert.DoesNotContain("transform:", frame);
        Assert.Contains("background-color:#FFEEDD;", frame, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("border-left:1px solid #008000;", frame, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("transform:rotate(90deg);", (string)Assert.Single(outer.Elements()).Attribute("style")!);
        Assert.Equal(4, Regex.Matches(html, ComponentPattern, RegexOptions.Singleline).Count);
    }

    private const string ComponentPattern = "<div class=\"report-component text-object\"[^>]*><div class=\"report-text-viewport\"[^>]*><div class=\"report-text-lines\"[^>]*>.*?</div></div></div>";

    /// <summary>窄长标签按旋转后的阅读方向排版，反向旋转同样围绕原框中心；斜角和倒置保持原视口。</summary>
    [Theory]
    [InlineData(90, true)]
    [InlineData(270, true)]
    [InlineData(45, false)]
    [InlineData(180, false)]
    public async Task FrxTextUsesLongEdgeForQuarterTurn(int angle, bool swapAxes)
    {
        string frx = $"""
            <Report><ReportPage Name="Page1"><ReportTitleBand Name="Title" Height="226.8">
              <TextObject Name="Label" Width="75.6" Height="226.8" Angle="{angle}" Text="Long label" HorzAlign="Right" VertAlign="Bottom" />
            </ReportTitleBand></ReportPage></Report>
            """;
        using MemoryStream input = new(Encoding.UTF8.GetBytes(frx));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new());
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        var result = await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout });
        string html = Encoding.UTF8.GetString(result.Content);
        XElement outer = XElement.Parse(Assert.Single(Regex.Matches(html, ComponentPattern, RegexOptions.Singleline).Cast<Match>()).Value);
        XElement viewport = Assert.Single(outer.Elements());
        string style = (string)viewport.Attribute("style")!;
        Assert.Contains(swapAxes ? "left:50%;top:50%;width:60mm;height:20mm;margin-left:-30mm;margin-top:-10mm;" : "inset:0;", style);
        Assert.Equal(swapAxes, style.Contains("line-height:normal;", StringComparison.Ordinal));
        Assert.Contains($"transform:rotate({angle}deg);transform-origin:center;", style);
        Assert.Contains("justify-content:flex-end;", style);
        Assert.Contains("text-align:right;", (string)Assert.Single(viewport.Elements()).Attribute("style")!);
        Assert.DoesNotContain("transform:", (string)outer.Attribute("style")!);
    }

    /// <summary>九种对齐组合使用整个文字块；旋转只作用于文字视口，固定框不携带transform。</summary>
    [Theory]
    [InlineData(TextHorizontalAlignment.Left, TextVerticalAlignment.Top)]
    [InlineData(TextHorizontalAlignment.Left, TextVerticalAlignment.Center)]
    [InlineData(TextHorizontalAlignment.Left, TextVerticalAlignment.Bottom)]
    [InlineData(TextHorizontalAlignment.Center, TextVerticalAlignment.Top)]
    [InlineData(TextHorizontalAlignment.Center, TextVerticalAlignment.Center)]
    [InlineData(TextHorizontalAlignment.Center, TextVerticalAlignment.Bottom)]
    [InlineData(TextHorizontalAlignment.Right, TextVerticalAlignment.Top)]
    [InlineData(TextHorizontalAlignment.Right, TextVerticalAlignment.Center)]
    [InlineData(TextHorizontalAlignment.Right, TextVerticalAlignment.Bottom)]
    public async Task TextLayerSeparatesRotationAndAlignsWholeBlock(TextHorizontalAlignment horizontal, TextVerticalAlignment vertical)
    {
        const string original = "A <script> & 中文\nB";
        TextLayoutContent content = new() { Text = original, Angle = 90, HorizontalAlignment = horizontal, VerticalAlignment = vertical,
            WordWrap = true, LineHeight = 1.5, Trimming = TextTrimming.None };
        XElement outer = await RenderComponent(content);
        string frame = (string)outer.Attribute("style")!;
        Assert.DoesNotContain("transform:", frame);
        Assert.Contains("background-color:#FFFF00;", frame);
        Assert.Contains("border-left:2px solid #FF0000;", frame);
        XElement viewport = Assert.Single(outer.Elements());
        Assert.Equal("report-text-viewport", (string?)viewport.Attribute("class"));
        string viewportStyle = (string)viewport.Attribute("style")!;
        Assert.Contains("transform:rotate(90deg);transform-origin:center;", viewportStyle);
        Assert.Contains("position:absolute;left:50%;top:50%;width:20mm;height:30mm;margin-left:-10mm;margin-top:-15mm;", viewportStyle);
        Assert.Contains("justify-content:" + (vertical switch { TextVerticalAlignment.Center => "center", TextVerticalAlignment.Bottom => "flex-end", _ => "flex-start" }) + ";", viewportStyle);
        XElement lines = Assert.Single(viewport.Elements());
        string style = (string)lines.Attribute("style")!;
        Assert.Contains("text-align:" + horizontal.ToString().ToLowerInvariant() + ";", style);
        Assert.Contains("white-space:pre-wrap;", style);
        Assert.Contains("line-height:1.5;", style);
        Assert.Equal(original, lines.Value);
        Assert.Empty(lines.Elements());
        Assert.Equal(original, content.Text);
    }

    /// <summary>关闭旋转不产生transform，换行/裁剪由文字行块消费而不是组件边框层。</summary>
    [Theory]
    [InlineData(TextTrimming.None)] [InlineData(TextTrimming.Character)] [InlineData(TextTrimming.Word)]
    [InlineData(TextTrimming.EllipsisCharacter)] [InlineData(TextTrimming.EllipsisWord)]
    public async Task TrimmingAndNoWrapStayOnTextBlock(TextTrimming trimming)
    {
        XElement outer = await RenderComponent(new() { Text = "long text", WordWrap = false, Trimming = trimming });
        XElement viewport = Assert.Single(outer.Elements());
        Assert.DoesNotContain("transform:", (string)viewport.Attribute("style")!);
        string style = (string)Assert.Single(viewport.Elements()).Attribute("style")!;
        Assert.Contains("white-space:pre;", style);
        Assert.Equal(trimming != TextTrimming.None, style.Contains("overflow:hidden;", StringComparison.Ordinal));
        Assert.Equal(trimming is TextTrimming.EllipsisCharacter or TextTrimming.EllipsisWord, style.Contains("text-overflow:ellipsis;", StringComparison.Ordinal));
    }

    /// <summary>只提取生产渲染的组件片段，使用XML节点校验嵌套层级而非全局字符串存在性。</summary>
    private static async Task<XElement> RenderComponent(TextLayoutContent content)
    {
        LayoutComponent component = new() { ComponentKind = "TextObject", Bounds = new(10, 10, 30, 20), Content = content,
            Foreground = "#0000FF", Background = "#FFFF00", BorderLines = ReportBorderLines.All, BorderColor = "#FF0000", BorderWidth = 2 };
        ReportLayoutDocument layout = new() { Pages = [new() { Width = 60, Height = 50, Bands = [new() { Components = [component] }] }] };
        var result = await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout });
        string html = Encoding.UTF8.GetString(result.Content);
        Match fragment = Regex.Match(html, ComponentPattern, RegexOptions.Singleline);
        Assert.True(fragment.Success, "普通文字缺少独立视口与行块。");
        return XElement.Parse(fragment.Value);
    }
}
