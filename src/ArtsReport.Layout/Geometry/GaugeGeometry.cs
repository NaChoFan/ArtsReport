using System.Globalization;
using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>将仪表读数转换为通用形状与静态文本。画布、准备页、打印及导出共用同一套几何。</summary>
public static class GaugeGeometry
{
    /// <summary>按量程构造局部坐标的仪表。数值超界时仅限位指针，不截断读数。</summary>
    /// <param name="gauge">包含量程、类型和尺寸的仪表对象。</param>
    /// <param name="value">已取得的当前行读数，不会再执行任何表达式。</param>
    /// <returns>原尺寸的独立容器，所有子对象均使用相对于容器的毫米坐标。</returns>
    public static ContainerObject Create(GaugeObject gauge, double value)
    {
        ArgumentNullException.ThrowIfNull(gauge);
        double range = gauge.Maximum - gauge.Minimum;
        if (!double.IsFinite(range) || range <= 0 || !double.IsFinite(value) || !Enum.IsDefined(gauge.Kind))
            throw new ReportLayoutException($"仪表 {gauge.Name} 的读数与量程必须为有限数，且上限须大于下限。");
        double ratio = Math.Clamp((value - gauge.Minimum) / range, 0, 1);
        double width = gauge.Width, height = gauge.Height;
        var result = new ContainerObject { Name = gauge.Name, Left = gauge.Left, Top = gauge.Top, Width = width, Height = height };
        if (gauge.DetailedScale || gauge.Kind == GaugeKind.Progress)
        {
            new GaugeScaleGeometry(gauge, result).Draw(ratio);
            return result;
        }
        string color = gauge.AccentColor;
        const string track = "#DFE8EF";
        if (gauge.Kind == GaugeKind.Radial)
        {
            // 半环和指针均使用归一化顶点，纵向保留四分之一高度放置读数。
            double radius = Math.Min(width * .46, height * .60);
            var arc = new List<ShapePoint>();
            for (int i = 0; i <= 48; i++) arc.Add(Polar(i / 48d, 49));
            for (int i = 48; i >= 0; i--) arc.Add(Polar(i / 48d, 40));
            Add(ShapeKind.Polygon, track, width / 2 - radius, height * .68 - radius, radius * 2, radius, arc);
            for (int i = 0; i <= 10; i++)
                Add(ShapeKind.Polyline, color, width / 2 - radius, height * .68 - radius, radius * 2, radius,
                    [Polar(i / 10d, 49), Polar(i / 10d, i % 5 == 0 ? 38 : 43)]);
            Add(ShapeKind.Polygon, color, width / 2 - radius, height * .68 - radius, radius * 2, radius,
                [new() { X = 47, Y = 99 }, Polar(ratio, 45), new() { X = 53, Y = 99 }]);
            Add(ShapeKind.Polyline, color, width / 2 - radius, height * .68 - radius, radius * 2, radius,
                [Polar(ratio, 0), Polar(ratio, 45)]);
            Add(ShapeKind.Ellipse, color, width / 2 - radius * .07, height * .68 - radius * .07, radius * .14, radius * .14);
        }
        else
        {
            double left = width * .05, length = width * .9;
            Add(ShapeKind.Rectangle, track, left, height * .29, length, height * .22);
            if (gauge.Kind == GaugeKind.Simple)
            {
                if (ratio > 0) Add(ShapeKind.Rectangle, color, left, height * .29, length * ratio, height * .22);
            }
            else
            {
                for (int i = 0; i <= 10; i++)
                    Add(ShapeKind.Rectangle, color, left + length * i / 10 - width * .002, height * .29, width * .004, height * (i % 5 == 0 ? .22 : .10));
                Add(ShapeKind.Triangle, color, left + length * ratio - width * .035, height * .48, width * .07, height * .20);
            }
        }
        result.Components.Add(new TextObject
        {
            Name = gauge.Name + "_Reading", Text = value.ToString("0.##", CultureInfo.InvariantCulture),
            Top = height * .75, Width = width, Height = height * .25, AllowExpressions = false,
            HorizontalAlignment = TextHorizontalAlignment.Center, Foreground = color, Bold = true,
            FontSize = Math.Min(14, Math.Max(1, height * .48)),
        });
        return result;

        // 仅把相对几何转成模型，不复用或改写模板中的子对象。
        void Add(ShapeKind kind, string paint, double x, double y, double w, double h, List<ShapePoint>? points = null)
        {
            result.Components.Add(new ShapeObject
            {
                Name = gauge.Name + "_Part" + result.Components.Count, Kind = kind, Left = x, Top = y,
                Width = w, Height = h, StrokeColor = paint, FillColor = kind == ShapeKind.Polyline ? null : paint,
                StrokeWidth = kind == ShapeKind.Polyline ? 1 : .12, Points = points ?? [],
            });
        }
    }

    /// <summary>由相对读数和半径计算半圆上的点。横纵坐标分别归一化到组件宽高。</summary>
    /// <param name="fraction">从左向右的读数比例。</param>
    /// <param name="radius">以外接矩形宽度百分比为单位的半径。</param>
    /// <returns>闭区间 0 至 100 内的相对坐标。</returns>
    private static ShapePoint Polar(double fraction, double radius) => new()
    {
        X = 50 - radius * Math.Cos(fraction * Math.PI),
        Y = 100 - 2 * radius * Math.Sin(fraction * Math.PI),
    };
}
