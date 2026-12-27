using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Designer;

/// <summary>直接使用空白设计器的创建、选择、撤销、属性和保存命令，核对有方向的线条与独立表格边框。</summary>
public sealed class DesignerLineAndBorderTests
{
    /// <summary>直线不使用普通组件的最小宽高，命中余量也不写入模板。</summary>
    /// <param name="dx">拖绘横向毫米位移。</param>
    /// <param name="dy">拖绘纵向毫米位移。</param>
    /// <returns>等待设计器导出 FRX 并由全新实例重开。</returns>
    [Theory]
    [InlineData(30, 0)]
    [InlineData(0, 5)]
    [InlineData(-30, 0)]
    [InlineData(0, -10)]
    [InlineData(-20, 5)]
    [InlineData(20, -10)]
    public async Task SignedPaletteDrawingSurvivesFrx(double dx, double dy)
    {
        DesignerState state = new();
        state.NewReport();
        var band = state.SelectedBand!;
        band.Height = 30;
        state.BeginComponentToolDrag(DesignerToolKind.Line);
        state.DrawPaletteItem(band, 40, 15, dx, dy);
        var line = Assert.IsType<LineObject>(state.SelectedComponent);
        Assert.Equal((40d, 15d, dx, dy), (line.Left, line.Top, line.Width, line.Height));
        Assert.Equal(dx != 0 && dy != 0, line.Diagonal);
        bool ascending = (dx < 0) != (dy < 0);
        Assert.Equal(ascending ? new[] { ComponentResizeHandle.BottomLeft, ComponentResizeHandle.TopRight }
            : new[] { ComponentResizeHandle.TopLeft, ComponentResizeHandle.BottomRight }, DesignerLineGeometry.Handles(line));
        Assert.DoesNotContain("width:-", DesignerLineGeometry.HitStyle(line, line.Left, line.Top, 3.2));
        Assert.DoesNotContain("height:-", DesignerLineGeometry.HitStyle(line, line.Left, line.Top, 3.2));
        state.SetSelectedBorderColor("#1256ab");
        state.UpdateLineWidth(line, "1.5");
        state.SetLineStyle(line, ReportBorderStyle.DashDot);
        string xml = await state.SaveTemplateAsync("lines.frx");
        var element = Assert.Single(XDocument.Parse(xml.TrimStart('\uFEFF')).Descendants("LineObject"));
        Assert.Equal("DashDot", (string?)element.Attribute("Border.Style"));
        Assert.Equal("2", (string?)element.Attribute("Border.Width"));
        DesignerState next = new();
        await next.OpenTemplateAsync(xml, "lines.frx");
        var loaded = Assert.Single(next.Report.Pages.SelectMany(page => page.Bands).SelectMany(item => item.Components).OfType<LineObject>());
        Assert.Equal(dx, loaded.Width, 6);
        Assert.Equal(dy, loaded.Height, 6);
        Assert.Equal(line.Color, loaded.Color);
        Assert.Equal(line.StrokeWidth, loaded.StrokeWidth);
        Assert.Equal(new[] { 3d, 1d, 1d, 1d }, loaded.DashPattern);
    }

    /// <summary>负向直线在容器内按外框移动，控制柄跨越另一个端点时保持固定端和线帽归属。</summary>
    [Fact]
    public void NestedLineCanCrossItsOriginAndRetainItsCaps()
    {
        DesignerState state = new() { IsGridSnapEnabled = false };
        var band = state.SelectedBand!;
        var owner = new ContainerObject { Width = 60, Height = 15 };
        band.Components.Add(owner);
        state.BeginComponentToolDrag(DesignerToolKind.Line);
        state.DrawPaletteItem(band, owner, 40, 5, -30, 0);
        var line = Assert.IsType<LineObject>(Assert.Single(owner.Components));
        line.StartCap.Style = LineCapStyle.Arrow;
        state.NudgeSelectedComponents(-50, 0);
        Assert.Equal((30d, 5d, -30d, 0d), (line.Left, line.Top, line.Width, line.Height));
        var content = Assert.IsType<LineLayoutContent>(ReportPrimitiveContentFactory.CreateLineLayout(line, 0).Content);
        Assert.Equal(LineCapStyle.Arrow, content.EndCap.Style);
        state.PreviewComponentResize(line, 30, 5, -30, 0, 40, 3, ComponentResizeHandle.BottomLeft);
        Assert.Equal((30d, 5d, 10d, 0d), (line.Left, line.Top, line.Width, line.Height));
        Assert.Equal(LineCapStyle.Arrow, line.StartCap.Style);
    }

    /// <summary>单击默认水平。非法节奏和宽度不能清除或截断用户已提交的虚线，撤销只恢复上一次合法输入。</summary>
    /// <returns>等待撤销重建独立的模板副本。</returns>
    [Fact]
    public async Task CustomPatternAndInvalidInputRespectUndo()
    {
        DesignerState state = new();
        state.AddLine();
        var line = Assert.IsType<LineObject>(state.SelectedComponent);
        Assert.Equal(0, line.Height);
        state.SetLineStyle(line, ReportBorderStyle.Dot);
        state.UpdateLinePattern(line, "6，2，1");
        state.UpdateLinePattern(line, "6,NaN");
        Assert.NotNull(state.ErrorMessage);
        state.UpdateLineWidth(line, "-1");
        Assert.Equal(1, line.StrokeWidth);
        Assert.Equal(new[] { 6d, 2d, 1d, 6d, 2d, 1d }, line.DashPattern);
        await state.UndoAsync();
        Assert.Equal(new[] { 1d, 1d }, Assert.IsType<LineObject>(state.SelectedComponent).DashPattern);
    }

    /// <summary>普通数值框输入的极小位移、自定义图案和命名色在 FRX 往返时不能丢失。</summary>
    /// <returns>等待设计器生成并重读模板。</returns>
    [Fact]
    public async Task FineLineAndNamedColorAreStable()
    {
        DesignerState state = new();
        state.AddLine();
        var line = Assert.IsType<LineObject>(state.SelectedComponent);
        Assert.Null(state.UpdateSelectedMeasurement(nameof(LineObject.Width), -.0001));
        state.UpdateLinePattern(line, "4.123456, 1");
        state.UpdateLineColor(line, "Firebrick");
        Assert.Equal("#b22222", line.Color);
        state.UpdateLineColor(line, "not-a-color");
        Assert.NotNull(state.ErrorMessage);
        string xml = await state.SaveTemplateAsync("fine.frx");
        await state.OpenTemplateAsync(xml, "fine.frx");
        var loaded = Assert.Single(state.Report.Pages.SelectMany(page => page.Bands).SelectMany(item => item.Components).OfType<LineObject>());
        Assert.Equal(-.0001, loaded.Width, 8);
        Assert.Equal("#b22222", loaded.Color);
        Assert.Equal(new[] { 4.123456, 1d }, loaded.DashPattern);
    }

    /// <summary>从新表格选择多格设统一样式，再单独修改一边，核对画布矢量层和三种模板重开后的结果。</summary>
    /// <param name="file">模板格式由文件后缀决定。</param>
    /// <returns>等待保存和重开。</returns>
    [Theory]
    [InlineData("grid.frx")]
    [InlineData("grid.json")]
    [InlineData("grid.xml")]
    public async Task TableBordersUseTheSameStrokeGeometryAsOutput(string file)
    {
        DesignerState state = new();
        state.SelectedBand!.Height = 50;
        state.AddTable();
        var table = Assert.IsType<TableObject>(state.SelectedComponent);
        var cell = table.Rows[0].Cells[0];
        state.SelectTableCell(table, cell);
        state.SelectTableCell(table, table.Rows[0].Cells[1], true);
        state.SetSelectedCellBorderStyle(ReportBorderStyle.Dot);
        state.UpdateTableCellBorderSide(table, cell, ReportBorderLines.Left, new() { Color = "#335577", Width = 2 });
        state.SetCellSideStyle(table, cell, ReportBorderLines.Left, ReportBorderStyle.DashDotDot);
        state.SetSelectedBorderLines(ReportBorderLines.Left | ReportBorderLines.Bottom);
        var (svg, error) = DesignerComponentVisualBuilder.BuildTableBorders(table, state.Report.Styles);
        Assert.Null(error);
        Assert.Contains("stroke-dasharray=\"6 2 2 2 2 2\"", svg);
        Assert.Contains("stroke=\"#335577\"", svg);
        Assert.Contains("stroke-dasharray=\"1 1\"", svg);
        string template = await state.SaveTemplateAsync(file);
        DesignerState next = new();
        await next.OpenTemplateAsync(template, file);
        var loaded = Assert.Single(next.Report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).OfType<TableObject>());
        var first = loaded.Rows[0].Cells[0];
        Assert.Equal(ReportBorderStyle.Dot, loaded.Rows[0].Cells[1].BorderStyle);
        Assert.Equal(ReportBorderLines.Left | ReportBorderLines.Bottom, first.BorderLines);
        Assert.Equal(ReportBorderStyle.DashDotDot, first.BorderSides!.Left!.Style);
        Assert.Equal("#335577", first.BorderSides.Left.Color);
        Assert.Equal(2, first.BorderSides.Left.Width);
    }
}
