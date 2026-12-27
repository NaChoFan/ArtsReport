using System.Xml.Linq;
using static ArtsReport.Export.Excel.OpenDocument.OdsNamespaces;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>把已验证的尾数数字属性和明确的Excel指数转换为ODF原生科学/工程数字，不计算原始值。</summary>
internal static class OdsScientificNumberConverter
{
    /// <summary>整数占位总数定义指数间隔；指数0占位定义最少位数，E+强制正号，E/E-仅保留负号。</summary>
    /// <param name="digits">已有唯一数字解析入口生成的尾数属性。</param>
    /// <param name="mantissa">尾数Excel代码，用于统计包含#的整数位数。</param>
    /// <param name="exponent">大写E、可选正负号和至少一个0；不含后续字面量。</param>
    /// <returns>可编辑的scientific-number；无法无损表达的缩放或未知指数为null。</returns>
    internal static XElement? Convert(XElement digits, string mantissa, string exponent)
    {
        // ODF科学数字没有display-factor，不能把尾逗号的缩放属性带到新元素或静默删除。
        if (digits.Attribute(Number + "display-factor") is not null || exponent.Length < 2 || exponent[0] != 'E') return null;
        bool forcedSign = exponent[1] == '+'; int start = exponent[1] is '+' or '-' ? 2 : 1;
        string placeholders = exponent[start..];
        if (placeholders.Length == 0 || placeholders.Any(character => character != '0')) return null;
        int interval = mantissa.Split('.')[0].Count(character => character is '0' or '#');
        if (interval == 0) return null;
        // 与Calc读写约定一致：最少整数位只数0，工程间隔数全部整数占位，不能把##0误作普通科学计数。
        return new XElement(Number + "scientific-number", digits.Attributes(), new XAttribute(Number + "exponent-interval", interval),
            new XAttribute(Number + "min-exponent-digits", placeholders.Length), new XAttribute(Number + "forced-exponent-sign", forcedSign ? "true" : "false"));
    }
}
