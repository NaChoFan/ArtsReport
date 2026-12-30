using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Rendering;

/// <summary>HTML须实际消费共享表格边线笔画，不将点划线或双线降为CSS实线/虚线。</summary>
public sealed class HtmlTableBorderGeometryTests
{
    /// <summary>五个已有可绘制非实线样式、四个边和统一/单边两条继承路径。</summary>
    /// <returns>样式、单一边及覆盖方式。</returns>
    public static IEnumerable<object[]> Cases()
    {
        foreach (ReportBorderStyle style in new[] { ReportBorderStyle.Dash, ReportBorderStyle.Dot, ReportBorderStyle.DashDot, ReportBorderStyle.DashDotDot, ReportBorderStyle.Double })
            foreach (ReportBorderLines edge in new[] { ReportBorderLines.Left, ReportBorderLines.Top, ReportBorderLines.Right, ReportBorderLines.Bottom })
                foreach (bool sideOverride in new[] { false, true }) yield return [style, edge, sideOverride];
    }

    /// <summary>实际SVG边线必须具有真实图案/双笔画、像素线宽和页面相位，输入快照保持。</summary>
    /// <param name="style">已有共享样式。</param><param name="edge">唯一显示边。</param><param name="sideOverride">是否从逐边覆盖取得样式。</param>
    [Theory][MemberData(nameof(Cases))]
    public async Task NonSolidEdgesReachActualHtml(ReportBorderStyle style, ReportBorderLines edge, bool sideOverride)
    {
        LayoutComponent component = Component(); var cell = Cell(component); cell.BorderLines = edge;
        if (sideOverride) cell.BorderSides = Sides(edge, new() { Style = style }); else cell.BorderStyle = style;
        string before = JsonSerializer.Serialize(component);
        string html = await Render(component); XElement svg = BorderLayer(html);
        XElement[] lines = svg.Elements().ToArray(); Assert.Equal(style == ReportBorderStyle.Double ? 2 : 1, lines.Length);
        foreach (var line in lines)
        {
            Assert.Equal("line", line.Name.LocalName); Assert.Equal("#123456", line.Attribute("stroke")?.Value);
            Assert.Equal(2, Number(line, "stroke-width"), 8);
            Assert.Equal(style == ReportBorderStyle.Double ? "square" : "butt", line.Attribute("stroke-linecap")?.Value);
        }
        if (style == ReportBorderStyle.Double)
        {
            string axis = edge is ReportBorderLines.Left or ReportBorderLines.Right ? "x1" : "y1";
            Assert.Equal(4, Math.Abs(Number(lines[0], axis) - Number(lines[1], axis)), 8);
            Assert.All(lines, line => Assert.Null(line.Attribute("stroke-dasharray")));
        }
        else
        {
            double[] expected = style switch { ReportBorderStyle.Dash => [6, 2], ReportBorderStyle.Dot => [2, 2], ReportBorderStyle.DashDot => [6, 2, 2, 2], _ => [6, 2, 2, 2, 2, 2] };
            double[] actual = lines[0].Attribute("stroke-dasharray")!.Value.Split(' ').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray(); Assert.Equal(expected, actual);
            double start = edge is ReportBorderLines.Left or ReportBorderLines.Right ? 7 * 96 / 25.4 : 5 * 96 / 25.4;
            Assert.Equal(start % expected.Sum(), Number(lines[0], "stroke-dashoffset"), 8);
        }
        Assert.Contains("border:none;", html); Assert.Contains("table-layout:fixed;", html);
        Assert.Contains("pointer-events:none", svg.Attribute("style")?.Value);
        Assert.Contains("A&lt;&amp;", html); Assert.Equal(before, JsonSerializer.Serialize(component));
    }

    /// <summary>全实线继续旧原生表格路径，不生成SVG，显式Solid覆盖统一Dash仍为旧路径。</summary>
    /// <param name="overridden">是否使用四边Solid覆盖。</param>
    [Theory][InlineData(false)][InlineData(true)]
    public async Task AllSolidUsesUnchangedNativeTablePath(bool overridden)
    {
        LayoutComponent component = Component(); var cell = Cell(component);
        if (overridden) { cell.BorderStyle = ReportBorderStyle.Dash; cell.BorderSides = new() { Left = new() { Style = ReportBorderStyle.Solid }, Top = new() { Style = ReportBorderStyle.Solid }, Right = new() { Style = ReportBorderStyle.Solid }, Bottom = new() { Style = ReportBorderStyle.Solid } }; }
        string html = await Render(component); Assert.DoesNotContain("table-border-layer", html);
        Assert.Contains("border-top:2px solid #123456", html); Assert.Contains("<table>", html);
        Assert.Contains("table-layout:fixed;", html);
        Assert.Contains("overflow-wrap:anywhere;", html);
    }

    /// <summary>未定义Custom图案仍拒绝，不能通过HTML消费入口伪造输出。</summary>
    [Fact]
    public async Task CustomStillFails()
    {
        LayoutComponent component = Component(); Cell(component).BorderStyle = ReportBorderStyle.Custom;
        await Assert.ThrowsAsync<ReportLayoutException>(() => Render(component));
    }

    /// <summary>粗双线必须遵守共享几何的尺寸门禁，不能在短格中输出反向角点。</summary>
    [Fact]
    public async Task DoubleTooWideForCellStillFails()
    {
        LayoutComponent component = Component(); Cell(component).BorderStyle = ReportBorderStyle.Double; Cell(component).BorderWidth = 100;
        await Assert.ThrowsAsync<ReportLayoutException>(() => Render(component));
    }

    /// <summary>非实线模式仍保留完整格文本、换行、对齐和内边距声明，不修改模型。</summary>
    [Fact]
    public async Task VectorBordersRetainCellTextAndPadding()
    {
        LayoutComponent component = Component(); var cell = Cell(component); cell.BorderStyle = ReportBorderStyle.DashDot;
        cell.Padding = new() { Left = 1, Top = 2, Right = 3, Bottom = 4 }; cell.Text = "A<&\nB";
        cell.HorizontalAlignment = TextHorizontalAlignment.Right; cell.VerticalAlignment = TextVerticalAlignment.Center;
        string html = await Render(component); Assert.Contains("A&lt;&amp;\nB", html);
        Assert.Contains("padding:2mm 3mm 4mm 1mm", html); Assert.Contains("text-align:right", html);
        Assert.Contains("vertical-align:middle;", html);
        Assert.Contains("justify-content:center", html); Assert.Contains("overflow:hidden", html);
    }

    /// <summary>有图案声明但关闭全部边时不输出线段，不由样式反向开启边框。</summary>
    [Fact]
    public async Task DisabledEdgesRemainAbsent()
    {
        LayoutComponent component = Component(); var cell = Cell(component); cell.BorderLines = ReportBorderLines.None; cell.BorderStyle = ReportBorderStyle.DashDot;
        Assert.Empty(BorderLayer(await Render(component)).Elements());
    }

    /// <summary>原点平移改变页面相位但不改变图案长度，负原点的余数须归一为正。</summary>
    [Fact]
    public async Task NegativePageOriginRetainsPositivePhase()
    {
        LayoutComponent component = Component(); component.Bounds = component.Bounds with { Left = -3, Top = 4 };
        var cell = Cell(component); cell.BorderStyle = ReportBorderStyle.Dash; cell.BorderLines = ReportBorderLines.Top;
        XElement line = Assert.Single(BorderLayer(await Render(component)).Elements());
        Assert.Equal(-3 * 96 / 25.4, Number(line, "x1"), 8);
        double expected = ((-3 * 96 / 25.4) % 8 + 8) % 8; Assert.Equal(expected, Number(line, "stroke-dashoffset"), 8);
    }

    /// <summary>非有限原点、负行高和越界合并格必须失败，不能输出非法CSS/SVG。</summary>
    /// <param name="invalid">有限的无效输入类别。</param>
    [Theory][InlineData(0)][InlineData(1)][InlineData(2)]
    public async Task InvalidFrozenGridFails(int invalid)
    {
        LayoutComponent component = Component(); Cell(component).BorderStyle = ReportBorderStyle.Dash;
        if (invalid == 0) component.Bounds = component.Bounds with { Left = double.NaN };
        if (invalid == 1) ((TableLayoutContent)component.Content!).Rows[0].Height = -1;
        if (invalid == 2) Cell(component).ColumnSpan = 2;
        await Assert.ThrowsAsync<ReportLayoutException>(() => Render(component));
    }

    /// <summary>外层组件高度进入 CSS 前必须有效，即使内部表格使用独立的冻结行高。</summary>
    /// <param name="height">非法的毫米高度。</param>
    [Theory]
    [InlineData(-1d)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public async Task InvalidComponentHeightFails(double height)
    {
        LayoutComponent component = Component();
        component.Bounds = component.Bounds with { Height = height };
        Cell(component).BorderStyle = ReportBorderStyle.Dash;
        await Assert.ThrowsAsync<ReportLayoutException>(() => Render(component));
    }

    /// <summary>构造固定物理尺寸的准备表格，线宽为像素而非毫米或磅。</summary>
    /// <returns>独立的单格组件。</returns>
    private static LayoutComponent Component() => new() { ComponentKind = nameof(TableObject), SourceName = "Border", Bounds = new(5, 7, 40, 12), BorderColor = "#123456", BorderWidth = 2,
        Content = new TableLayoutContent { PreserveColumnWidths = true, ColumnWidths = [40], Rows = [new() { Height = 12, Cells = [new() { Text = "A<&", ColumnSpan = 1, RowSpan = 1, BorderLines = ReportBorderLines.All }] }] } };

    /// <summary>读取夹具唯一格，避免为测试复制样式继承算法。</summary>
    /// <param name="component">固定夹具。</param><returns>唯一格。</returns>
    private static TableLayoutCell Cell(LayoutComponent component) => ((TableLayoutContent)component.Content!).Rows[0].Cells[0];

    /// <summary>只给指定边声明覆盖，其余边保持可空继承。</summary>
    /// <param name="edge">单一边。</param><param name="side">独立覆盖。</param><returns>四边容器。</returns>
    private static ReportBorderSides Sides(ReportBorderLines edge, ReportBorderSide side) => edge switch { ReportBorderLines.Left => new() { Left = side }, ReportBorderLines.Top => new() { Top = side }, ReportBorderLines.Right => new() { Right = side }, _ => new() { Bottom = side } };

    /// <summary>调用公开HTML渲染器消费冻结模型，不导入FRX或重新准备。</summary>
    /// <param name="component">固定准备组件。</param><returns>实际HTML正文。</returns>
    private static async Task<string> Render(LayoutComponent component)
    { var result = await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = new() { Pages = [new() { Width = 100, Height = 80, Bands = [new() { Components = [component] }] }] } }); return Encoding.UTF8.GetString(result.Content); }

    /// <summary>独立提取实际SVG子树，不把整份HTML当作XML。</summary>
    /// <param name="html">实际HTML。</param><returns>边线SVG。</returns>
    private static XElement BorderLayer(string html)
    { Match match = Regex.Match(html, "<svg class=\"table-border-layer\"[\\s\\S]*?</svg>"); Assert.True(match.Success); return XElement.Parse(match.Value); }

    /// <summary>以不受当前文化影响的方式读取实际属性数值。</summary>
    /// <param name="element">实际线节点。</param><param name="attribute">数值属性。</param><returns>实际双精度数值。</returns>
    private static double Number(XElement element, string attribute) => double.Parse(element.Attribute(attribute)!.Value, CultureInfo.InvariantCulture);
}
