using System.Globalization;
using System.Xml.Linq;

namespace ArtsReport.Compatibility.FastReport;

/// <summary>准备页严格标量读取：有声明但无效必须拒绝，不能套模板设计期缺省容错。</summary>
internal static class FpxValues
{
    internal static string? Text(FpxPreparedXmlNode node, string name) => node.Attributes.TryGetValue(name, out string? value) ? value : null;

    internal static double Number(FpxPreparedXmlNode node, string name, double fallback, bool nonnegative = false)
    {
        string? text = Text(node, name);
        if (text is null) return fallback;
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value) ||
            Math.Abs(value) > 1_000_000 || nonnegative && value < 0)
            throw FpxDiagnostics.At("FPX数值属性无效或超过恢复范围：" + name, node);
        return value;
    }

    internal static bool Boolean(FpxPreparedXmlNode node, string name, bool fallback)
    {
        string? value = Text(node, name);
        return value is null ? fallback : bool.TryParse(value, out bool result) ? result : throw FpxDiagnostics.At("FPX布尔属性无效：" + name, node);
    }

    internal static void Attributes(FpxPreparedXmlNode node, IReadOnlySet<string> allowed, IReadOnlySet<string>? ignored = null)
    {
        foreach (XName name in node.Attributes.Keys)
            if (name.NamespaceName.Length != 0 || !allowed.Contains(name.LocalName) && ignored?.Contains(name.LocalName) != true)
                throw FpxDiagnostics.At("FPX属性尚未恢复，拒绝有损加载：" + name.LocalName, node);
        if (!string.IsNullOrWhiteSpace(node.Text)) throw FpxDiagnostics.At("FPX可视对象不支持直接正文子节点", node);
    }

    internal static void Choice(FpxPreparedXmlNode node, string name, params string[] choices)
    {
        string? value = Text(node, name);
        if (value is not null && !choices.Contains(value, StringComparer.OrdinalIgnoreCase))
            throw FpxDiagnostics.At("FPX属性值尚未支持：" + name, node);
    }
}
