using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>把已确定的基础绘图参数转换为布局内容；不求表达式、不处理模板事件或分页，供准备与原生快照恢复共用。</summary>
public static class ReportPrimitiveContentFactory
{
    /// <summary>直线的设计位移可以为负。准备时按真实端点生成非负外框，避免分页、预览和准备文件误判尺寸。</summary>
    /// <param name="source">保留原始绘制方向的模板直线。</param>
    /// <param name="bandTop">所属带顶部的毫米坐标。</param>
    /// <returns>具有独立绘制参数和线帽的准备组件。</returns>
    public static LayoutComponent CreateLineLayout(LineObject source, double bandTop)
    {
        var line = CreateLine(source);
        LayoutRectangle bounds = new(source.Left, bandTop + source.Top, source.Width, source.Height);
        if (bounds.Width < 0 || bounds.Height < 0)
        {
            var (x1, y1, x2, y2) = LineDrawingGeometry.GetEndpoints(line, bounds.Width, bounds.Height);
            double dx = (x2 - x1) * bounds.Width;
            double dy = (y2 - y1) * bounds.Height;
            bounds = new(bounds.Left + Math.Min(x1 * bounds.Width, x2 * bounds.Width),
                bounds.Top + Math.Min(y1 * bounds.Height, y2 * bounds.Height), Math.Abs(dx), Math.Abs(dy));
            // 绘图端按从左到右或从上到下布置正向端点。反向展开时让线帽留在原来的物理端点。
            bool swap = dx < 0 || (dx == 0 && dy < 0);
            if (swap) (line.StartCap, line.EndCap) = (line.EndCap, line.StartCap);
            if (line.Diagonal) line.Reverse = swap ? dy > 0 : dy < 0;
        }
        return new() { SourceName = source.Name, ComponentKind = nameof(LineObject), Bounds = bounds, Content = line };
    }

    /// <summary>将确定条码值编码为独立内容，正常准备和原生参数恢复共用；不求表达式、取数或布局。</summary>
    /// <param name="source">条码编码及显示设置。</param>
    /// <param name="resolvedValue">调用方已确定的最终值，绝不作为C#或字段表达式执行。</param>
    /// <returns>模块、相对宽度和明确诊断。</returns>
    public static BarcodeLayoutContent CreateBarcode(BarcodeObject source, string resolvedValue)
    {
        ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(resolvedValue);
        return BarcodePatternGenerator.CreateContent(source, resolvedValue);
    }

    /// <summary>复制确定图片及外观；来源必须由调用方先解析，此处不取数、不访问外部资源。</summary>
    /// <param name="source">图片模型。</param>
    /// <param name="resolvedSource">准备阶段或资源表已经确定的来源。</param>
    /// <returns>独立图片布局内容。</returns>
    public static PictureLayoutContent CreatePicture(PictureObject source, string resolvedSource)
    {
        ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(resolvedSource);
        double Padding(double value, double size) => Math.Clamp(double.IsFinite(value) ? value : 0, 0, size / 2);
        return new() { Source = resolvedSource, SourceKind = source.SourceKind, SizeMode = source.SizeMode, ImageAlign = source.ImageAlign, Shape = source.Shape,
            ShowErrorImage = source.ShowErrorImage, TransparentColor = source.TransparentColor, Angle = ((source.Angle % 360) + 360) % 360,
            Grayscale = source.Grayscale, Transparency = Math.Clamp(double.IsFinite(source.Transparency) ? source.Transparency : 0, 0, 1), Tile = source.Tile,
            PaddingLeft = Padding(source.Padding.Left, source.Width), PaddingRight = Padding(source.Padding.Right, source.Width),
            PaddingTop = Padding(source.Padding.Top, source.Height), PaddingBottom = Padding(source.Padding.Bottom, source.Height) };
    }

    /// <summary>复制形状几何与专用磅笔画参数，不复用可变源对象。</summary>
    /// <param name="source">确定的形状模型。</param>
    /// <returns>独立形状绘制内容。</returns>
    public static ShapeLayoutContent CreateShape(ShapeObject source)
    {
        ArgumentNullException.ThrowIfNull(source);
        ShapeGeometry.Validate(source.Kind, source.Points);
        return new()
        {
            Kind = source.Kind, StrokeColor = source.StrokeColor, StrokeWidth = source.StrokeWidth,
            FillColor = source.Kind == ShapeKind.Polyline ? null : source.FillColor,
            FillPattern = source.Kind != ShapeKind.Polyline && source.FillPattern is { } brush ? brush with { } : null,
            Points = source.Kind is ShapeKind.Polyline or ShapeKind.Polygon
                ? source.Points.Select(point => new ShapePoint { X = point.X, Y = point.Y }).ToList() : []
        };
    }

    /// <summary>复制直线参数并复用既有虚线规范化，线帽不共享可变实例。</summary>
    /// <param name="source">确定的直线模型。</param>
    /// <returns>独立直线绘制内容。</returns>
    public static LineLayoutContent CreateLine(LineObject source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new() { Color = source.Color, StrokeWidth = Math.Max(.1, source.StrokeWidth), Diagonal = source.Diagonal, Reverse = source.Reverse,
            StartCap = new() { Style = source.StartCap.Style, Width = source.StartCap.Width, Height = source.StartCap.Height },
            EndCap = new() { Style = source.EndCap.Style, Width = source.EndCap.Width, Height = source.EndCap.Height }, DashPattern = LineDashPattern.Normalize(source.DashPattern) };
    }

    /// <summary>复制已经确定的勾选结果；布尔表达式只由正常准备流程求值，此方法不解释代码。</summary>
    /// <param name="source">复选框外观与说明文字。</param>
    /// <param name="isChecked">最终选中状态。</param>
    /// <returns>独立复选框绘制内容。</returns>
    public static CheckBoxLayoutContent CreateCheckBox(CheckBoxObject source, bool isChecked)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new() { IsChecked = isChecked, Text = source.Text, CheckColor = source.CheckColor, CheckedSymbol = source.CheckedSymbol,
            UncheckedSymbol = source.UncheckedSymbol, CheckWidthRatio = Math.Clamp(source.CheckWidthRatio, .2, 2) };
    }
}
