using System.Buffers.Binary;
using SkiaSharp;

namespace ArtsReport.Export.Common;

/// <summary>旧宿主普通文字的链接字体及模拟字重。系统缺少目标字体时继续走 Skia 的通用匹配。</summary>
internal static class SkiaLegacyFont
{
    /// <summary>为常见西文字体查找旧宿主使用的中文链接字体，调用者负责释放返回的字体。</summary>
    /// <param name="family">系统解析后的主字体名称。</param>
    /// <param name="style">应用于主字体和链接字体的字形要求。</param>
    /// <returns>可用的宋体实例，无链接规则或系统缺少该字体时返回空。</returns>
    internal static SKTypeface? MatchChineseFamily(string family, SKFontStyle style)
    {
        if (!string.Equals(family, "Microsoft Sans Serif", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(family, "Arial", StringComparison.OrdinalIgnoreCase)) return null;
        var linked = SKFontManager.Default.MatchFamily("SimSun", style);
        if (linked is null || linked.FamilyName is "SimSun" or "宋体") return linked;
        // 个别字体管理器会返回默认字体代替未安装的名称，不能给通用回退字体套用宋体比例。
        linked.Dispose();
        return null;
    }

    /// <summary>区分真实字重和系统模拟字重，模拟时以常规字形加同色描边，避免导出成分散的模拟字体。</summary>
    /// <param name="typeface">由字体段持有的实例，替换成功才释放原实例。</param>
    /// <param name="requested">原始字重和倾斜要求。</param>
    /// <returns>本段是否还需要在轮廓两侧补画粗体。</returns>
    internal static bool UseStrokeForBold(ref SKTypeface typeface, SKFontStyle requested)
    {
        // 可变字体的当前实例可与 OS/2 默认字重不同，不能凭默认值把真实粗体换成描边。
        if (requested.Weight < 600 || typeface.GetTableSize(0x66766172u) != 0) return false;
        byte[]? os2 = typeface.GetTableData(0x4f532f32u);
        if (os2 is not { Length: >= 64 } || BinaryPrimitives.ReadUInt16BigEndian(os2.AsSpan(4)) >= 600
            || (os2[63] & 0x20) != 0) return false;
        using SKFontStyle normal = new(400, requested.Width, requested.Slant);
        var regular = SKFontManager.Default.MatchFamily(typeface.FamilyName, normal);
        if (regular is null) return false;
        typeface.Dispose();
        typeface = regular;
        return true;
    }
}
