using System.Text.RegularExpressions;

namespace ArtsReport.Layout;

/// <summary>共用历史RTF内嵌表达式边界，不解码RTF，不将最内层方括号政策改为普通Text的最外层政策。</summary>
public static class ReportRtfExpressionParser
{
    private static readonly Regex ExpressionPattern = new(@"\[[^\[\]]+\]");

    /// <summary>按实际求值顺序列出非空方括号片段；表达式含括号，位置与长度为源RTF的UTF-16单位。</summary>
    /// <param name="content">原始Content，控制字和分组不预先剥离。</param>
    /// <returns>按源顺序排列的表达式及零基起点/长度；只识别边界、不求值。</returns>
    public static IReadOnlyList<(string Expression, int Index, int Length)> Find(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return ExpressionPattern.Matches(content).Select(match => (match.Value, match.Index, match.Length)).ToArray();
    }

    /// <summary>沿相同边界逐段替换，每个匹配仅调用一次；返回原文与替换结果，不负责RTF转义。</summary>
    /// <param name="content">原始Content。</param>
    /// <param name="replace">接收含括号表达式、零基源起点及长度的回调；异常原样传播。</param>
    /// <returns>替换后的内容；未匹配文字原样保留。</returns>
    public static string Replace(string content, Func<(string Expression, int Index, int Length), string> replace)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(replace);
        return ExpressionPattern.Replace(content, match => replace((match.Value, match.Index, match.Length)));
    }
}
