using System.Text;
using ArtsReport.Export.Common;
using ArtsReport.Rendering;
using SkiaSharp;

namespace ArtsReport.Export.Pdf;

/// <summary>单文档字体收集/子集所有权；不跨报表缓存，不持有业务Report或重新取数。</summary>
internal sealed class PdfFontSession : ISkiaTextTypefaceResolver, IDisposable
{
    private readonly Dictionary<FontKey, Usage> _usage = [];
    private readonly Dictionary<FontKey, SKTypeface?> _fonts = [];
    private readonly HashSet<FontKey> _checkedEmbedding = [];
    private readonly HashSet<FontKey> _rejected = [];
    /// <inheritdoc/>
    public bool IsCollecting { get; private set; } = true;

    /// <inheritdoc/>
    public SKTypeface? Resolve(SKTypeface original, string text, uint[] glyphs)
    {
        FontKey key = Key(original);
        if (_checkedEmbedding.Add(key) && PdfFontSubsetter.GetRestriction(original.GetTableData(0x4f532f32u)) is "EmbeddingRestricted" or "BitmapOnlyEmbedding")
            throw new ReportRenderingException("字体许可不允许嵌入当前轮廓，请由宿主选择具有适当许可的字体。");
        if (IsCollecting)
        {
            if (!_usage.TryGetValue(key, out Usage? usage)) _usage.Add(key, usage = new());
            foreach (Rune rune in text.EnumerateRunes()) usage.Unicodes.Add((uint)rune.Value);
            foreach (uint glyph in glyphs) usage.Glyphs.Add(checked((ushort)glyph));
            return null;
        }
        // 图片失败提示等不在字体收集阶段读取的资源诊断保持原字体，不能将新字符画成空白。
        if (_rejected.Contains(key) || !_fonts.TryGetValue(key, out SKTypeface? font) || !_usage.TryGetValue(key, out Usage? known) ||
            glyphs.Any(glyph => glyph > ushort.MaxValue || !known.Glyphs.Contains((ushort)glyph)) || text.EnumerateRunes().Any(rune => !known.Unicodes.Contains((uint)rune.Value))) return null;
        return font;
    }

    /// <inheritdoc/>
    public void Reject(SKTypeface original) { _rejected.Add(Key(original)); }

    private static FontKey Key(SKTypeface face)
    { using SKFontStyle style = face.FontStyle; return new(face.FamilyName, style.Weight, style.Width, style.Slant); }

    /// <summary>实际绘制前统一完成子集。受限嵌入明确失败，禁止子集/不支持/库缺失则保留原字体。</summary>
    internal void Build(CancellationToken cancellationToken = default)
    {
        if (!IsCollecting) throw new InvalidOperationException("字体会话已完成收集。");
        foreach ((FontKey key, Usage usage) in _usage)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using SKFontStyle style = new(key.Weight, key.Width, key.Slant);
            using SKTypeface original = SKTypeface.FromFamilyName(key.Family, style);
            PdfFontSubsetResult result = PdfFontSubsetter.Create(original, usage.Unicodes, usage.Glyphs);
            if (result.Reason is "EmbeddingRestricted" or "BitmapOnlyEmbedding")
                throw new ReportRenderingException("字体许可不允许嵌入当前轮廓，请由宿主选择具有适当许可的字体。");
            SKTypeface? subset = null;
            if (result.Content is not null)
            {
                using SKData data = SKData.CreateCopy(result.Content);
                subset = SKTypeface.FromData(data);
                if (subset is not null)
                {
                    // 系统可以用常规字形模拟粗体或斜体，子集文件重新打开后可能只剩常规体。
                    // 即使字形编号和前进宽度一致，也必须保留原字重、宽度等级及倾斜方式。
                    using SKFontStyle actual = subset.FontStyle;
                    if (actual.Weight != key.Weight || actual.Width != key.Width || actual.Slant != key.Slant)
                    {
                        subset.Dispose();
                        subset = null;
                    }
                }
            }
            _fonts.Add(key, subset);
        }
        IsCollecting = false;
    }

    /// <inheritdoc/>
    public void Dispose() { foreach (SKTypeface? font in _fonts.Values) font?.Dispose(); _fonts.Clear(); _usage.Clear(); _checkedEmbedding.Clear(); _rejected.Clear(); }

    private sealed record FontKey(string Family, int Weight, int Width, SKFontStyleSlant Slant);
    private sealed class Usage
    {
        internal HashSet<uint> Unicodes { get; } = [];
        internal HashSet<ushort> Glyphs { get; } = [];
    }
}
