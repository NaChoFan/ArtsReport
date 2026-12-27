using System.Text;
using ArtsReport.Layout;
using SkiaSharp;
using SkiaSharp.HarfBuzz;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Common;

/// <summary>同一行文字的字体回退、HarfBuzz宽度及绘制资源；PDF、PNG和自动尺寸共享，不缓存跨调用本机对象。</summary>
internal sealed class SkiaShapedTextLine : IDisposable
{
    private readonly List<FontRun> _runs;
    private readonly SkiaFontEnvelope _metrics;
    private readonly bool _underline;
    private readonly float _leftBearing;

    /// <summary>接管已整形的字体段，并从主字号确定普通文字的绘制原点。</summary>
    /// <param name="runs">本行拥有的字体段，随行一同释放。</param>
    /// <param name="width">各段真实前进量之和，不含测量留量。</param>
    /// <param name="metrics">按共享基线合并后的升部和降部。</param>
    /// <param name="text">普通文本布局信息，其他内容为空。</param>
    /// <param name="size">主字体在当前画布单位下的字号。</param>
    private SkiaShapedTextLine(List<FontRun> runs, float width, SkiaFontEnvelope metrics, TextLayoutContent? text, float size)
    {
        _runs = runs;
        Width = width;
        _metrics = metrics;
        _underline = text is { Underline: true, IsCellular: false };
        // 旧宿主左对齐文字起点约留主字体的 0.152 em。链接字体放大不影响这个起点，也不挪动外框。
        _leftBearing = text is { UseLegacyFontMetrics: true, HorizontalAlignment: ArtsReport.Core.TextHorizontalAlignment.Left }
            ? size / 6.6f : 0;
    }

    /// <summary>整形后各连续字体段的累计前进宽度，单位由创建时的字号决定。</summary>
    internal float Width { get; }
    /// <summary>实际各字体共同基线下的垂直包络加推荐留白，不能仅取某个字体的最大总行距。</summary>
    internal float LineHeight => _metrics.Height;
    /// <summary>相对于基线的最小上升坐标，保持Skia负数方向。</summary>
    internal float Ascent => _metrics.Ascent;
    /// <summary>基线向下的最大距离。</summary>
    internal float Descent => _metrics.Descent;
    /// <summary>各实际字体中最大的非负推荐留白。</summary>
    internal float Leading => _metrics.Leading;

    /// <summary>批量创建一组行；枚举或整形中途失败时释放前面已完成的行。</summary>
    internal static List<SkiaShapedTextLine> CreateLines(IEnumerable<string> lines, LayoutComponent style, float size, SKColor color)
    {
        List<SkiaShapedTextLine> resolved = [];
        try { foreach (string line in lines) resolved.Add(Create(line, style, size, color)); return resolved; }
        catch { foreach (var line in resolved) line.Dispose(); throw; }
    }

    /// <summary>测量与绘制使用同一创建流程，临时资源在返回前释放。</summary>
    internal static float MeasureWidth(string text, LayoutComponent style, float size)
    {
        using var line = Create(text, style, size, SKColors.Black);
        return line.Width;
    }

    /// <summary>按字符覆盖选择字体，连续同族作为一段整形；空行仍保留主字体的垂直指标。</summary>
    internal static SkiaShapedTextLine Create(string text, LayoutComponent style, float size, SKColor color)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(style);
        if (!float.IsFinite(size) || size <= 0) throw new ArgumentOutOfRangeException(nameof(size), "整形字号必须为正有限值。");
        using var primary = SkiaTextStyle.CreateTypeface(style);
        using SKFont font = new(primary, size);
        string family = primary.FamilyName;
        SKFontStyle fontStyle = SkiaTextStyle.CreateFontStyle(style);
        bool legacy = style.Content is TextLayoutContent { UseLegacyFontMetrics: true };
        using var linked = legacy ? SkiaLegacyFont.MatchChineseFamily(family, fontStyle) : null;
        using var linkedFont = linked is null ? null : new SKFont(linked, size);
        string ResolveFamily(Rune rune)
        {
            if (font.ContainsGlyph(rune.Value)) return family;
            if (linkedFont is not null && (rune.Value is >= 0x2E80 and <= 0x9FFF or >= 0xF900 and <= 0xFAFF or >= 0xFF00 and <= 0xFFEF)
                && linkedFont.ContainsGlyph(rune.Value)) return linked!.FamilyName;
            using var fallback = SKFontManager.Default.MatchCharacter(family, fontStyle, ["en", "zh-Hans"], rune.Value);
            return fallback?.FamilyName ?? family;
        }
        var segments = SegmentFontFamilies(text, family, ResolveFamily);
        if (segments.Count == 0) segments = [new(string.Empty, family)];
        List<FontRun> runs = [];
        float width = 0;
        SkiaFontEnvelope envelope = new();
        try
        {
            foreach (var segment in segments)
            {
                // 旧宿主对链接到宋体的字形使用 110% 的字号，主字体和其他回退段保持原字号。
                float runSize = linked is not null && segment.FontFamily == linked.FamilyName ? size * 1.1f : size;
                var run = FontRun.Create(segment, fontStyle, runSize, color, legacy);
                runs.Add(run);
                width += run.Width;
                var metrics = run.Paint.FontMetrics;
                envelope.Include(metrics.Ascent, metrics.Descent, metrics.Leading);
            }
            // 少数字体总指标小于字号时仍保留最小字号行框；返回的三个指标与绘制行距保持同一总和。
            envelope.EnsureMinimumHeight(size);
            return new(runs, width, envelope, style.Content as TextLayoutContent, size);
        }
        catch
        {
            foreach (var run in runs) run.Dispose();
            throw;
        }
    }

    /// <summary>保持PDF既有按Unicode码点选择字体的策略；不是完整双向段排序或跨字体emoji簇匹配。</summary>
    internal static IReadOnlyList<FontFamilyRun> SegmentFontFamilies(string text, string primaryFamily, Func<Rune, string> resolveFamily)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(primaryFamily);
        ArgumentNullException.ThrowIfNull(resolveFamily);
        List<FontFamilyRun> runs = [];
        StringBuilder current = new();
        string? currentFamily = null;
        foreach (Rune rune in text.EnumerateRunes())
        {
            string family = resolveFamily(rune);
            family = string.IsNullOrWhiteSpace(family) ? primaryFamily : family;
            if (currentFamily is not null && !string.Equals(currentFamily, family, StringComparison.Ordinal))
            { runs.Add(new(current.ToString(), currentFamily)); current.Clear(); }
            currentFamily = family;
            current.Append(rune.ToString());
        }
        if (current.Length > 0) runs.Add(new(current.ToString(), currentFamily ?? primaryFamily));
        return runs;
    }

    /// <summary>从左侧起点按整形宽度推进字体段；上层负责行块方向、裁剪与对齐。</summary>
    /// <param name="canvas">上层已完成坐标换算的绘图画布。</param>
    /// <param name="x">按整行对齐的文字起点。</param>
    /// <param name="baseline">当前行的共享基线。</param>
    /// <param name="fonts">PDF 的字体收集或绘制会话，空时直接使用原字体。</param>
    /// <param name="raster">是否按位图字形覆盖率绘制模拟粗体，不影响真实粗体及整形宽度。</param>
    internal void Draw(SKCanvas canvas, float x, float baseline, ISkiaTextTypefaceResolver? fonts = null, bool raster = false)
    {
        x += _leftBearing;
        // 原生普通文字的线宽约为字号的 5.7%，线心在基线下约 1/12 字号。
        // 左端已按整行对齐，使用总前进宽度跨过空格和回退字体，避免分段接缝。
        if (_underline && Width > 0 && fonts?.IsCollecting != true)
        {
            SKPaint text = _runs[0].Paint;
            using SKPaint stroke = new() { Color = text.Color, StrokeWidth = text.TextSize * .057f, IsAntialias = true };
            float y = baseline + text.TextSize / 12;
            canvas.DrawLine(x, y, x + Width, y, stroke);
        }
        foreach (var run in _runs)
        {
            SKTypeface? subset = fonts?.Resolve(run.Typeface, run.Text, run.Shape.Codepoints);
            if (fonts?.IsCollecting != true)
            {
                if (raster && subset is null && run.Paint.Style == SKPaintStyle.StrokeAndFill)
                {
                    // 抗锯齿位图的边缘覆盖更宽。只调整模拟描边，不修改整形时的字体、字距和字号。
                    using var rasterPaint = run.Paint.Clone();
                    rasterPaint.StrokeWidth = rasterPaint.TextSize / 40;
                    canvas.DrawShapedText(run.Shaper, run.Text, x, baseline, rasterPaint);
                }
                else if (subset is null) canvas.DrawShapedText(run.Shaper, run.Text, x, baseline, run.Paint);
                else
                {
                    using SKPaint paint = run.Paint.Clone(); paint.Typeface = subset;
                    using SKShaper shaper = new(subset);
                    var shape = shaper.Shape(run.Text, paint);
                    // 留用原测量和基线；子集若改变整形则停用并回退原字体，不能悄悄改变排版。
                    string? mismatch = !shape.Codepoints.SequenceEqual(run.Shape.Codepoints) ? "字形编号" :
                        !shape.Clusters.SequenceEqual(run.Shape.Clusters) ? "文字簇" : !shape.Points.SequenceEqual(run.Shape.Points) ? "字形位置" :
                        Math.Abs(shape.Width - run.Shape.Width) > .0001f ? "文字宽度" :
                        Math.Abs(paint.FontMetrics.Ascent - run.Paint.FontMetrics.Ascent) > .0001f || Math.Abs(paint.FontMetrics.Descent - run.Paint.FontMetrics.Descent) > .0001f ? "垂直指标" : null;
                    if (mismatch is not null)
                    {
                        // 不放宽任何比较，也不补偿坐标；本段回到原绘制，后续同字体停用子集。
                        fonts!.Reject(run.Typeface);
                        canvas.DrawShapedText(run.Shaper, run.Text, x, baseline, run.Paint);
                    }
                    else canvas.DrawShapedText(shaper, run.Text, x, baseline, paint);
                }
            }
            x += run.Width;
        }
    }

    /// <summary>将已整形glyph及位置转换为字形轮廓；SVG不再依赖查看器重排或安装同一字体。</summary>
    internal void DrawOutlines(SKCanvas canvas, float x, float baseline)
    {
        foreach (var run in _runs)
        {
            using SKFont font = new(run.Typeface, run.Paint.TextSize, run.Paint.TextScaleX, run.Paint.TextSkewX);
            for (int index = 0; index < run.Shape.Codepoints.Length; index++)
            {
                ushort glyph = checked((ushort)run.Shape.Codepoints[index]);
                using SKPath? path = font.GetGlyphPath(glyph);
                if (path is null || path.IsEmpty)
                {
                    // 空格/控制符无墨迹可以省略；有墨迹的位图/彩色字体不能悄悄丢字或冒充矢量轮廓。
                    float[] widths = new float[1]; SKRect[] bounds = new SKRect[1];
                    font.GetGlyphWidths(new ushort[] { glyph }, widths, bounds, run.Paint);
                    if (!bounds[0].IsEmpty) throw new ReportRenderingException("SVG字体字形包含无法提取的轮廓，请使用PNG或PDF导出。");
                    continue;
                }
                var point = run.Shape.Points[index];
                canvas.Save();
                try { canvas.Translate(x + point.X, baseline + point.Y); canvas.DrawPath(path, run.Paint); }
                finally { canvas.Restore(); }
            }
            x += run.Width;
        }
    }

    /// <inheritdoc/>
    public void Dispose() { foreach (var run in _runs) run.Dispose(); }

    /// <summary>不拥有资源的连续字体段描述。</summary>
    internal sealed record FontFamilyRun(string Text, string FontFamily);

    /// <summary>集中管理一段整形所需的本机资源，包括构造中途失败路径。</summary>
    private sealed record FontRun(string Text, SKTypeface Typeface, SKPaint Paint, SKShaper Shaper, SKShaper.Result Shape) : IDisposable
    {
        /// <summary>宽度与轮廓位置来自同一份整形结果，禁止按Unicode字符重新查字形。</summary>
        internal float Width => Shape.Width;
        /// <summary>只有整形成功才转交所有权，中途异常立即释放已分配资源。</summary>
        /// <param name="segment">连续使用同一字体族的文字。</param>
        /// <param name="style">最终粗体和斜体组合。</param>
        /// <param name="size">当前段实际绘制字号，单位与画布一致。</param>
        /// <param name="color">本段前景色。</param>
        /// <param name="legacy">是否允许区分真实粗体与旧宿主模拟描边。</param>
        /// <returns>持有本机字体、整形器和画笔的字体段。</returns>
        internal static FontRun Create(FontFamilyRun segment, SKFontStyle style, float size, SKColor color, bool legacy)
        {
            var typeface = SKTypeface.FromFamilyName(segment.FontFamily, style) ?? SKTypeface.Default;
            SKPaint? paint = null; SKShaper? shaper = null;
            try
            {
                bool stroke = legacy && SkiaLegacyFont.UseStrokeForBold(ref typeface, style);
                paint = new() { Typeface = typeface, TextSize = size, Color = color, IsAntialias = true, SubpixelText = true };
                if (stroke)
                {
                    // 保持实际前进量和字号，避免对真实粗体重复加粗。
                    paint.Style = SKPaintStyle.StrokeAndFill;
                    paint.StrokeWidth = size / 32;
                }
                shaper = new(typeface);
                return new(segment.Text, typeface, paint, shaper, shaper.Shape(segment.Text, paint));
            }
            catch { shaper?.Dispose(); paint?.Dispose(); typeface.Dispose(); throw; }
        }
        /// <inheritdoc/>
        public void Dispose() { Shaper.Dispose(); Paint.Dispose(); Typeface.Dispose(); }
    }
}
