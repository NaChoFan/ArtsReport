using System.Drawing;
using System.Globalization;

namespace FastReport;

/// <summary>兼容宿主读取字体属性，无需在非 Windows 环境创建 GDI 字体。</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Interoperability", "CA1416", Justification = "仅解析旧 API 需要的枚举常量，读取实际 GDI 字体的转换方法单独标注 Windows。")]
public sealed class FontDescription
{
    /// <summary>解析 FRX 的字体族、磅数与字形。</summary>
    internal FontDescription(string text)
    {
        var parts = text.Split(',', StringSplitOptions.TrimEntries);
        Name = parts[0];
        Size = parts.Length > 1 && float.TryParse(parts[1].Replace("pt", ""), NumberStyles.Float,
            CultureInfo.InvariantCulture, out float size) ? size : 10;
        if (parts.Length > 2 && Enum.TryParse<FontStyle>(string.Join(",", parts.Skip(2)).Replace("style=", ""), true, out var style)) Style = style;
    }
    /// <summary>字体族名称。</summary>
    public string Name { get; }
    /// <summary>以磅表示的字号。</summary>
    public float Size { get; }
    /// <summary>原始字形标记。</summary>
    public FontStyle Style { get; }
    /// <summary>FRX 字号统一按磅传输。</summary>
    public GraphicsUnit Unit => GraphicsUnit.Point;
    /// <summary>旧宿主显式构造的字体转换为平台无关描述，所有权仍归调用者。</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static implicit operator FontDescription(Font font) => new(FormattableString.Invariant($"{font.Name}, {font.SizeInPoints}pt, style={font.Style}"));
    /// <summary>输出使用固定小数点的原生字体描述。</summary>
    public override string ToString() => FormattableString.Invariant($"{Name}, {Size}pt, style={Style}");
}
