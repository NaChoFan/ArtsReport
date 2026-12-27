using ArtsReport.Layout;
using SkiaSharp;

namespace ArtsReport.Export.Common;

/// <summary>以相同的相对尺寸在位图和 PDF 上绘制复选标记。独立标记的边线统一由组件边框负责。</summary>
internal static class SkiaCheckBoxSymbol
{
    /// <summary>有说明文字时保留文字前的小框。没有说明文字时按组件短边居中，仅画当前状态对应的符号。</summary>
    /// <param name="canvas">输出端当前页面的画布，使用其原有变换。</param>
    /// <param name="bounds">复选框整体坐标，单位与画布相同。</param>
    /// <param name="labelBox">带说明文字时位于文字前的小框。</param>
    /// <param name="content">本行求值后冻结的符号状态。</param>
    /// <param name="paint">调用端创建的独立描边画笔，绘制期间可能调整线宽与填充方式。</param>
    internal static void Draw(SKCanvas canvas, SKRect bounds, SKRect labelBox, CheckBoxLayoutContent content, SKPaint paint)
    {
        SKRect symbol;
        if (string.IsNullOrEmpty(content.Text))
        {
            // 原生独立标记不自带矩形，未选中且未指定反选符号时需要完整透出下面的内容。
            float side = Math.Min(bounds.Width, bounds.Height);
            if (side <= 0) return;
            float radius = side / 4;
            symbol = new(bounds.MidX - radius, bounds.MidY - radius, bounds.MidX + radius, bounds.MidY + radius);
            paint.StrokeWidth = side * .1f * (float)Math.Clamp(content.CheckWidthRatio, .2, 2);
        }
        else
        {
            canvas.DrawRect(labelBox, paint);
            symbol = SKRect.Inflate(labelBox, -2, -2);
        }

        if (CheckBoxSymbolGeometry.IsFilled(content))
        {
            paint.Style = SKPaintStyle.Fill;
            canvas.DrawRect(symbol, paint);
            return;
        }
        foreach (CheckBoxSymbolLine line in CheckBoxSymbolGeometry.GetLines(content))
        {
            canvas.DrawLine(
                symbol.Left + ((float)line.X1 * symbol.Width),
                symbol.Top + ((float)line.Y1 * symbol.Height),
                symbol.Left + ((float)line.X2 * symbol.Width),
                symbol.Top + ((float)line.Y2 * symbol.Height),
                paint);
        }
    }
}
