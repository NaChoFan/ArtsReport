using System.Xml.Linq;
using static ArtsReport.Export.Excel.OpenDocument.OdsNamespaces;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>按每段原生单位建立完整格式投影，以格级选择跨单位，数据级仍只引用同类样式。</summary>
internal static class OdsMixedNumericFormatConverter
{
    /// <summary>投影保存所有条件/段位；普通数字以空段占位，日期/时间的不可达段用有效字段副本满足原生语法。</summary>
    /// <param name="sections">已完整验证的二至三段数字定义，不依赖当前格的值。</param>
    /// <param name="conditions">原数字规划的前段条件，数量比段数少一，顺序不变。</param>
    /// <param name="register">当前工作簿唯一公共数据登记入口。</param>
    /// <returns>默认单位投影和前段格级条件引用，不缩放/取绝对值/改写原始数值。</returns>
    internal static OdsDataFormat Register(IReadOnlyList<OdsNumericFormatSection> sections, IReadOnlyList<string> conditions, Func<XElement, string> register)
    {
        string[] names = new string[sections.Count];
        for (int selected = 0; selected < sections.Count; selected++)
        {
            XName kind = sections[selected].Definition.Name;
            bool temporal = kind == Number + "date-style" || kind == Number + "time-style";
            List<XElement> parts = [];
            for (int index = 0; index < sections.Count; index++)
            {
                // 日期/时间不能只有空文字。外层格条件与这里的条件完全同序，非所选段不可达，
                // 用所选的有效字段副本保留条件位置和符号上下文，不编造日期字段或跨类引用。
                XElement part = index == selected || temporal ? new(sections[selected].Definition) : new(kind, new XElement(Number + "text", ""));
                part.Name = kind; parts.Add(part);
            }
            // 不能只登记所选的单段：那会丢失真实负段与任意阈值段之间的符号差别。
            XElement root = parts[^1];
            for (int index = 0; index < conditions.Count; index++)
            {
                XElement child = parts[index]; child.Add(new XAttribute(Style + "volatile", "true"));
                string target = register(child);
                root.Add(new XElement(Style + "map", new XAttribute(Style + "condition", conditions[index]), new XAttribute(Style + "apply-style-name", target)));
            }
            names[selected] = register(root);
        }
        OdsCellFormatMap[] maps = conditions.Select((condition, index) => new OdsCellFormatMap(condition, names[index])).ToArray();
        return new(names[^1]) { NumericMaps = maps };
    }
}
