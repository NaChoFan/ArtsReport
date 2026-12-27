using ArtsReport.Core;
using ArtsReport.Export.Pdf;
using ArtsReport.Layout;
using SkiaSharp;

namespace ArtsReport.Tests.Export.Pdf;

/// <summary>使用PDF生产绘制入口进行像素回归，不依赖PDF查看器或仅检查行距计算函数。</summary>
public sealed class PdfTextRasterTests
{
    /// <summary>表格必须把单格对齐传入真实PDF绘制；以墨迹位置而非仅检查布局属性验收。</summary>
    [Theory]
    [InlineData(TextHorizontalAlignment.Center, TextVerticalAlignment.Center, false)]
    [InlineData(TextHorizontalAlignment.Right, TextVerticalAlignment.Bottom, false)]
    [InlineData(TextHorizontalAlignment.Center, TextVerticalAlignment.Center, true)]
    [InlineData(TextHorizontalAlignment.Right, TextVerticalAlignment.Bottom, true)]
    public void TableCellAlignmentMovesActualInk(TextHorizontalAlignment horizontal, TextVerticalAlignment vertical, bool merged)
    {
        var origin = Render(TextHorizontalAlignment.Left, TextVerticalAlignment.Top, merged);
        var moved = Render(horizontal, vertical, merged);
        Assert.True(moved.X > origin.X + 25, $"水平墨迹未按{horizontal}移动：{origin.X}→{moved.X}");
        Assert.True(moved.Y > origin.Y + 25, $"垂直墨迹未按{vertical}移动：{origin.Y}→{moved.Y}");

        static (int X, int Y) Render(TextHorizontalAlignment horizontal, TextVerticalAlignment vertical, bool merged)
        {
            using SKBitmap bitmap = new(200, 200); using SKCanvas canvas = new(bitmap); canvas.Clear(SKColors.White);
            TableLayoutCell cell = new() { Text = "HH", WordWrap = false, ColumnSpan = merged ? 2 : 1, RowSpan = merged ? 2 : 1,
                BorderLines = ReportBorderLines.None, HorizontalAlignment = horizontal, VerticalAlignment = vertical };
            TableLayoutContent table = new() { ColumnWidths = merged ? [20, 20] : [40],
                Rows = merged ? [new() { Height = 20, Cells = [cell] }, new() { Height = 20 }] : [new() { Height = 40, Cells = [cell] }] };
            SkiaPdfWriter.DrawComponent(canvas, new LayoutComponent
            {
                Bounds = new(10, 10, 40, 40), FontFamily = "Arial", FontSize = 12, Foreground = "#000000", BorderLines = ReportBorderLines.None,
                Content = table,
            }, SKPoint.Empty);
            canvas.Flush(); List<(int X, int Y)> ink = [];
            for (int y = 0; y < bitmap.Height; y++) for (int x = 0; x < bitmap.Width; x++)
                if (bitmap.GetPixel(x, y).Red < 128) ink.Add((x, y));
            Assert.NotEmpty(ink); return (ink.Min(point => point.X), ink.Min(point => point.Y));
        }
    }

    /// <summary>不同换行编码及混合空行应生成与规范LF文本完全相同的墨迹，不能把独立CR吞掉。</summary>
    [Theory]
    [InlineData("HHH\rHHH", "HHH\nHHH")]
    [InlineData("HHH\r\nHHH", "HHH\nHHH")]
    [InlineData("HHH\r\n\rHHH\r", "HHH\n\nHHH\n")]
    public void NewlineEncodingsProduceIdenticalPixels(string input, string normalized)
    {
        SKColor[] expected = Render(normalized);
        Assert.Contains(expected, pixel => pixel.Red < 128);
        Assert.Equal(expected, Render(input));

        static SKColor[] Render(string text)
        {
            using SKBitmap bitmap = new(240, 300);
            using SKCanvas canvas = new(bitmap);
            canvas.Clear(SKColors.White);
            SkiaPdfWriter.DrawComponent(canvas, new LayoutComponent
            {
                Bounds = new(5, 5, 70, 90), FontFamily = "Arial", FontSize = 20,
                Foreground = "#000000", Content = new TextLayoutContent
                { Text = text, WordWrap = false, VerticalAlignment = TextVerticalAlignment.Bottom }
            }, SKPoint.Empty);
            canvas.Flush();
            return bitmap.Pixels;
        }
    }

    /// <summary>重复相同字形使字体上升部保持一致，以墨迹行起点验证实际行进距离及垂直对齐不改变行距。</summary>
    [Theory]
    [InlineData(0, TextVerticalAlignment.Top)]
    [InlineData(0, TextVerticalAlignment.Center)]
    [InlineData(0, TextVerticalAlignment.Bottom)]
    [InlineData(1.5, TextVerticalAlignment.Top)]
    [InlineData(1.5, TextVerticalAlignment.Center)]
    [InlineData(1.5, TextVerticalAlignment.Bottom)]
    [InlineData(2, TextVerticalAlignment.Top)]
    [InlineData(2, TextVerticalAlignment.Center)]
    [InlineData(2, TextVerticalAlignment.Bottom)]
    public void RenderedTextRowsUseLayoutLineAdvance(double factor, TextVerticalAlignment alignment)
    {
        const int scale = 4;
        using SKBitmap bitmap = new(800, 900);
        using (SKCanvas canvas = new(bitmap))
        {
            canvas.Clear(SKColors.White);
            canvas.Scale(scale);
            SkiaPdfWriter.DrawComponent(canvas, new LayoutComponent
            {
                Bounds = new(10, 10, 50, 60), FontFamily = "Arial", FontSize = 20,
                Foreground = "#000000", Content = new TextLayoutContent
                { Text = "HHH\nHHH\nHHH", LineHeight = factor, WordWrap = false, VerticalAlignment = alignment }
            }, SKPoint.Empty);
            canvas.Flush();
        }

        List<int> starts = [];
        bool previousInk = false;
        for (int y = 0; y < bitmap.Height; y++)
        {
            bool ink = false;
            for (int x = 0; x < bitmap.Width && !ink; x++)
            {
                SKColor pixel = bitmap.GetPixel(x, y);
                ink = pixel.Red < 128 && pixel.Green < 128 && pixel.Blue < 128;
            }
            if (ink && !previousInk) starts.Add(y);
            previousInk = ink;
        }
        Assert.Equal(3, starts.Count);
        double expected = 20 * (factor > 0 ? factor : 1.2) * scale;
        // 抗锯齿和像素取整允许1像素误差，但不能掩盖FontSpacing替代字号倍率的差异。
        Assert.InRange(starts[1] - starts[0], expected - 1, expected + 1);
        Assert.InRange(starts[2] - starts[1], expected - 1, expected + 1);
    }
}
