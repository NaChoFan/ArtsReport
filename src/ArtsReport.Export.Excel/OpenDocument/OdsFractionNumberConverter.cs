using System.Globalization;
using System.Xml.Linq;
using static ArtsReport.Export.Excel.OpenDocument.OdsNamespaces;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>读取ODF 1.3可忠实表达的?分数掩码，保留整数部分是否存在以及固定/可变分母。</summary>
internal static class OdsFractionNumberConverter
{
    /// <summary>从当前位置尝试读取单个分数字段；整数校验委托给已有唯一数字解析入口。</summary>
    /// <param name="code">已去掉区域/颜色首部的完整单段。</param>
    /// <param name="start">可能的整数或分子起点。</param>
    /// <param name="integerParser">已有整数分组及前导零校验器。</param>
    /// <param name="end">成功时字段末尾的下一位置；失败时保持起点。</param>
    /// <returns>原生fraction，不能无损表达或不是分数字段时为null。</returns>
    internal static XElement? Read(string code, int start, Func<string, XElement?> integerParser, out int end)
    {
        end = start; int cursor = start; XElement? integer = null;
        if (code[cursor] is '0' or '#')
        {
            while (cursor < code.Length && "0#,".Contains(code[cursor])) cursor++;
            if (cursor + 1 >= code.Length || code[cursor] != ' ' || code[cursor + 1] != '?') return null;
            integer = integerParser(code[start..cursor]);
            if (integer is null || integer.Attribute(Number + "display-factor") is not null) return null;
            cursor++;
        }
        int numeratorStart = cursor;
        while (cursor < code.Length && code[cursor] == '?') cursor++;
        int numeratorDigits = cursor - numeratorStart;
        if (numeratorDigits == 0 || cursor >= code.Length || code[cursor++] != '/') return null;
        int denominatorStart = cursor;
        while (cursor < code.Length && (code[cursor] == '?' || char.IsAsciiDigit(code[cursor]))) cursor++;
        string denominator = code[denominatorStart..cursor];
        bool variable = denominator.Length > 0 && denominator.All(character => character == '?');
        int fixedValue = 0;
        // Calc固定分母采用Int32；可变上界选全9以完整保存位数，不能截断或引入扩展属性。
        if (variable ? denominator.Length > 9 : denominator.Length == 0 || denominator[0] == '0'
            || !int.TryParse(denominator, NumberStyles.None, CultureInfo.InvariantCulture, out fixedValue) || fixedValue <= 0) return null;
        XElement fraction = new(Number + "fraction", new XAttribute(Number + "min-numerator-digits", numeratorDigits),
            new XAttribute(Number + "grouping", integer?.Attribute(Number + "grouping")?.Value ?? "false"));
        if (integer is not null) fraction.Add(new XAttribute(integer.Attribute(Number + "min-integer-digits")!));
        if (variable)
        {
            fraction.Add(new XAttribute(Number + "min-denominator-digits", denominator.Length),
                new XAttribute(Number + "max-denominator-value", new string('9', denominator.Length)));
        }
        else fraction.Add(new XAttribute(Number + "denominator-value", fixedValue));
        end = cursor; return fraction;
    }
}
