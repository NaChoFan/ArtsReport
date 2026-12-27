using System.Globalization;

namespace ArtsReport.Scripting.DisplayRules;

/// <summary>冻结一次旧版预览使用的两种页码文字。仅替换数字占位符，不执行语言包中的格式表达式。</summary>
public sealed class NativePageNumberFormats
{
    /// <summary>取得当前页的文字模板，{0} 表示逻辑页码。</summary>
    public string Page { get; }

    /// <summary>取得含总页数的文字模板，{0} 为逻辑页码，{1} 为本次准备统计的总页数。</summary>
    public string PageOf { get; }

    /// <summary>固定当前语言资源，空值或空白采用桌面兼容入口的默认中文文字。</summary>
    /// <param name="page">语言资源中的 PageN 文本。</param>
    /// <param name="pageOf">语言资源中的 PageNofM 文本。</param>
    public NativePageNumberFormats(string? page = null, string? pageOf = null)
    {
        Page = string.IsNullOrWhiteSpace(page) ? "第{0}页" : page;
        PageOf = string.IsNullOrWhiteSpace(pageOf) ? "第{0}页共{1}页" : pageOf;
    }

    /// <summary>在基础表达式求值期间输出当前页文字。未提供总页数时只使用 PageN 模板。</summary>
    /// <param name="number">当前页的逻辑页码。</param>
    /// <param name="total">当前统计值，单页码格式传空引用。</param>
    /// <returns>可作为文字排版的页码，不二次解析为表达式。</returns>
    public string Format(int number, int? total)
    {
        string format = total is int count
            ? PageOf.Replace("{1}", count.ToString(CultureInfo.CurrentCulture), StringComparison.Ordinal)
            : Page;
        return format.Replace("{0}", number.ToString(CultureInfo.CurrentCulture), StringComparison.Ordinal);
    }
}
