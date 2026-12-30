using System.Globalization;
using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>按仪表的真实尺寸绘制带标值的表盘。局部坐标统一为毫米，输出为既有矢量和文字图元。</summary>
internal sealed class GaugeScaleGeometry(GaugeObject gauge, ContainerObject result)
{
    private readonly double _width = gauge.Width;
    private readonly double _height = gauge.Height;

    /// <summary>验证刻度数量和尺寸后绘制单次读数，避免异常分段数导致界面或打印无限展开。</summary>
    internal void Draw(double ratio)
    {
        double[] dimensions = [_width, _height, gauge.PointerHeight, gauge.PointerWidth, gauge.MajorTickLength,
            gauge.MinorTickLength, gauge.MajorTickWidth, gauge.MinorTickWidth, gauge.LabelFontSize, gauge.FontSize ?? 9];
        if (dimensions.Any(v => !double.IsFinite(v) || v < 0) || _width <= 0 || _height <= 0 ||
            !double.IsFinite(gauge.Rotation) || !double.IsFinite(gauge.SweepAngle) || gauge.SweepAngle is <= 0 or > 360 ||
            gauge.MajorDivisions is < 0 or > 100 || gauge.MinorDivisions is < 0 or > 20)
            throw new ReportLayoutException($"仪表 {gauge.Name} 的尺寸、角度或刻度分段无效。");
        bool radial = gauge.Kind == GaugeKind.Radial;
        int major = gauge.MajorDivisions > 0 ? gauge.MajorDivisions : !radial ? 5 : gauge.SweepAngle <= 180 ? 4 : 10;
        int minor = gauge.MinorDivisions > 0 ? gauge.MinorDivisions : radial && gauge.SweepAngle > 180 ? 5 : 4;
        if (radial) DrawDial(ratio, major, minor);
        else DrawBar(ratio, major, minor);
    }

    /// <summary>刻度盘原点位于组件中心。指针、刻度及标值共用同一角度，标值保持正向可读。</summary>
    private void DrawDial(double ratio, int major, int minor)
    {
        double size = Math.Min(_width, _height), cx = _width / 2, cy = _height / 2;
        double rotation = (gauge.Rotation % 360 - 90) * Math.PI / 180;
        double sweep = gauge.SweepAngle * Math.PI / 180;
        (double X, double Y) Polar(double angle, double radius) =>
            (cx + radius * Math.Cos(angle), cy + radius * Math.Sin(angle));

        if (gauge.BorderLines != ReportBorderLines.None && gauge.BorderWidth > 0)
            Circle("Face", size, gauge.BorderColor, gauge.Background, gauge.BorderWidth);
        double mark = size * .315;
        for (int i = 0; i <= major * minor; i++)
        {
            if (i == major * minor && gauge.SweepAngle == 360) break;
            bool primary = i % minor == 0;
            double fraction = (double)i / (major * minor), angle = rotation + (fraction - .5) * sweep;
            double length = TickLength(primary, size / 12, size / 24);
            Tick(primary, Polar(angle, mark - length / 2), Polar(angle, mark + length / 2));
            if (primary) Label(ScaleText(fraction), Polar(angle, size * .405), false);
        }
        double direction = rotation + (ratio - .5) * sweep;
        double reach = gauge.PointerHeight > 0 ? Math.Min(size * .5, gauge.PointerHeight) : size * .28;
        double half = gauge.PointerWidth > 0 ? gauge.PointerWidth / 2 : size * .017;
        Pointer(Polar(direction + Math.PI / 2, half), Polar(direction, reach), Polar(direction - Math.PI / 2, half));
        Circle("Hub", size * .06, gauge.AccentColor, gauge.AccentColor, .15);
        if (!string.IsNullOrWhiteSpace(gauge.LabelText))
            Label(gauge.LabelText, Polar(rotation + Math.PI, size * .35), true);
    }

    /// <summary>直尺、双侧刻度尺和百分比条共用旋转后的局部坐标，纵向时自动交换长短轴。</summary>
    private void DrawBar(double ratio, int major, int minor)
    {
        double angle = gauge.Rotation % 360 * Math.PI / 180;
        double cos = Math.Cos(angle), sin = Math.Sin(angle);
        bool vertical = Math.Abs(sin) > Math.Abs(cos);
        double w = vertical ? _height : _width, h = vertical ? _width : _height;
        double scale = Math.Min(_width / (w * Math.Abs(cos) + h * Math.Abs(sin)),
            _height / (h * Math.Abs(cos) + w * Math.Abs(sin)));
        (double X, double Y) At(double x, double y) => (
            _width / 2 + ((x - w / 2) * cos - (y - h / 2) * sin) * scale,
            _height / 2 + ((x - w / 2) * sin + (y - h / 2) * cos) * scale);
        void Bar(double start, double length, double thickness)
        {
            if (length <= 0 || thickness <= 0) return;
            double top = (h - thickness) / 2;
            Pointer(At(start, top), At(start + length, top), At(start + length, top + thickness), At(start, top + thickness));
        }

        if (gauge.Kind == GaugeKind.Progress)
        {
            double length = gauge.SmallPointer ? Math.Min(w, gauge.PointerWidth > 0 ? gauge.PointerWidth : w * .1) : w * ratio;
            double x = gauge.SmallPointer ? Math.Clamp(w * ratio - length / 2, 0, w - length) : 0;
            Bar(x, length, gauge.PointerHeight > 0 ? Math.Min(h, gauge.PointerHeight) : h);
            // 百分比型原生标签可能保存了设计时的读数，每行都应从当前量程重新计算。
            string percent = (ratio * 100).ToString("0.##", CultureInfo.InvariantCulture) + "%";
            string? caption = gauge.LabelText;
            if (!string.IsNullOrWhiteSpace(caption) && !caption.TrimEnd().EndsWith('%')) percent = caption + " " + percent;
            Label(percent, At(w / 2, h / 2), true);
            return;
        }
        bool dual = gauge.Kind == GaugeKind.Simple;
        double edge = Math.Min(w * .2, h / 4), span = w - 2 * edge;
        for (int i = 0; i <= major * minor; i++)
        {
            bool primary = i % minor == 0;
            double fraction = (double)i / (major * minor), x = edge + span * fraction;
            double length = TickLength(primary, h * .4, h * .24);
            double half = length / 2;
            if (dual)
            {
                double gap = h / 15;
                Tick(primary, At(x, h / 2 - half), At(x, h / 2 - gap));
                Tick(primary, At(x, h / 2 + gap), At(x, h / 2 + half));
            }
            else Tick(primary, At(x, h / 2 - half), At(x, h / 2 + half));
            if (!primary) continue;
            Label(ScaleText(fraction), At(x, h * .2), false);
            if (dual) Label(ScaleText(fraction), At(x, h * .84), false);
        }
        if (dual)
            Bar(edge, span * ratio, gauge.PointerHeight > 0 ? gauge.PointerHeight : h * .08);
        else
        {
            double x = edge + span * ratio, y = h / 2;
            double half = gauge.PointerWidth > 0 ? gauge.PointerWidth / 2 : h * .072;
            double length = gauge.PointerHeight > 0 ? gauge.PointerHeight : h * .4;
            Pointer(At(x, y), At(x + half, y + length * .3), At(x + half, y + length),
                At(x - half, y + length), At(x - half, y + length * .3));
        }
        if (!dual && !string.IsNullOrWhiteSpace(gauge.LabelText)) Label(gauge.LabelText, At(w / 2, h * .85), true);
    }

    private double TickLength(bool primary, double majorLength, double minorLength) =>
        primary ? gauge.MajorTickLength > 0 ? gauge.MajorTickLength : majorLength
            : gauge.MinorTickLength > 0 ? gauge.MinorTickLength : minorLength;

    private string ScaleText(double fraction) =>
        (gauge.Minimum + (gauge.Maximum - gauge.Minimum) * fraction).ToString("0.##", CultureInfo.InvariantCulture);

    private ShapePoint Point((double X, double Y) position) => new()
    {
        X = Math.Clamp(position.X / _width * 100, 0, 100),
        Y = Math.Clamp(position.Y / _height * 100, 0, 100),
    };

    private void Tick(bool primary, (double X, double Y) from, (double X, double Y) to)
    {
        double pixels = primary ? gauge.MajorTickWidth : gauge.MinorTickWidth;
        if (pixels <= 0) return;
        result.Components.Add(new ShapeObject
        {
            Name = gauge.Name + "_Tick" + result.Components.Count, Kind = ShapeKind.Polyline,
            Width = _width, Height = _height, StrokeWidth = pixels * 72 / 96,
            StrokeColor = primary ? gauge.MajorTickColor : gauge.MinorTickColor, Points = [Point(from), Point(to)],
        });
    }

    private void Pointer(params (double X, double Y)[] corners) => result.Components.Add(new ShapeObject
    {
        Name = gauge.Name + "_Pointer", Kind = ShapeKind.Polygon, Width = _width, Height = _height,
        StrokeWidth = gauge.PointerBorderColor is null ? .1 : .75, StrokeColor = gauge.PointerBorderColor ?? gauge.AccentColor,
        FillColor = gauge.AccentColor, Points = corners.Select(Point).ToList(),
    });

    private void Circle(string role, double diameter, string stroke, string? fill, double pixels) =>
        result.Components.Add(new ShapeObject
        {
            Name = gauge.Name + "_" + role, Kind = ShapeKind.Ellipse, Left = (_width - diameter) / 2,
            Top = (_height - diameter) / 2, Width = diameter, Height = diameter,
            StrokeWidth = pixels * 72 / 96, StrokeColor = stroke, FillColor = fill,
        });

    private void Label(string text, (double X, double Y) at, bool caption)
    {
        double points = caption ? gauge.LabelFontSize : gauge.FontSize ?? 9;
        double em = points * 25.4 / 72, height = Math.Min(_height, em * 1.55);
        double width = Math.Min(_width, em * (text.Length * .68 + .5));
        result.Components.Add(new TextObject
        {
            Name = gauge.Name + (caption ? "_Label" : "_Scale" + result.Components.Count),
            Text = text, AllowExpressions = false, WordWrap = false, Padding = new(),
            Left = Math.Clamp(at.X - width / 2, 0, _width - width),
            Top = Math.Clamp(at.Y - height / 2, 0, _height - height), Width = width, Height = height,
            HorizontalAlignment = TextHorizontalAlignment.Center, VerticalAlignment = TextVerticalAlignment.Center,
            Foreground = gauge.Foreground ?? "#000000", FontSize = points,
            FontFamily = (caption ? gauge.LabelFontFamily : null) ?? gauge.FontFamily ?? "Segoe UI",
        });
    }
}
