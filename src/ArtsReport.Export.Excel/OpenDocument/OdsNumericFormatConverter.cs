using System.Xml.Linq;
using static ArtsReport.Export.Excel.OpenDocument.OdsNamespaces;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>规划一至三段数字及末尾文字段，支持独立文字；数字保留原生value()映射，文字交格级类型条件引用。</summary>
internal static class OdsNumericFormatConverter
{
    /// <summary>先验证全部段及前两段条件，再经当前工作簿唯一样式入口登记，不能截断未知后段。</summary>
    /// <param name="code">布局中的完整Excel数字格式。</param>
    /// <param name="register">唯一样式目录的登记回调。</param>
    /// <returns>默认数据样式和可空文字段引用；不支持时为null。</returns>
    internal static OdsDataFormat? Register(string code, Func<XElement, string> register)
    {
        List<string>? raw = Split(code); if (raw is null || raw.Count > 4) return null;
        OdsNumericFormatSection? textSection = null;
        OdsNumericFormatSection? tail = OdsNumericFormatParser.ParseText(raw[^1]);
        // 共用词法结果识别真实@，不能将引号或转义内的@当作文字段。
        // 省写末尾文字段不等于省略数字段显式为空，保留前一/二数字段的既有正负零规则。
        if (raw.Count == 4 || tail?.HasAtPlaceholder == true)
        {
            textSection = tail;
            if (textSection is null) return null;
            raw.RemoveAt(raw.Count - 1);
        }
        List<OdsNumericFormatSection> sections = [];
        // 独立文字格式的数值显示为General；仅继承区域，不把文字颜色/前后缀作用到数字。
        if (raw.Count == 0) sections.Add(General(textSection!, preserveCondition: false));
        foreach (string text in raw)
        {
            OdsNumericFormatSection? section = OdsNumericFormatParser.Parse(text);
            if (section is null) return null;
            sections.Add(section);
        }
        bool explicitConditions = sections.Any(section => section.Condition is not null);
        if (explicitConditions)
        {
            if (sections.Count == 3 && sections[2].Condition is not null) return null;
            // 单独的条件前缀没有正文，按Calc规则补General；引用空串则仍是显式空显示。
            if (sections.Count == 1 && !sections[0].HasSourceBody)
                sections[0] = General(sections[0], preserveCondition: true);
            // 未写回退不等于尾分号的空回退；保留General而不是隐藏所有未命中的数值。
            if (sections[^1].Condition is not null) sections.Add(General(sections[^1], preserveCondition: false));
        }
        string[] conditions = Enumerable.Range(0, sections.Count - 1).Select(index => explicitConditions
            ? sections[index].Condition ?? (index == 0 ? "value()>0" : "value()<0")
            : sections.Count == 2 ? "value()>=0" : index == 0 ? "value()>0" : "value()<0").ToArray();
        if (sections.Count == 2 && conditions[0] == "value()>0")
        {
            // Calc会将无第二条件的双段>0归并为>=0，改变零值回退和负数符号角色。
            // 用显式互补条件覆盖其余有限值，增加永不命中的空兜底；普通/混合单位共用这一编码。
            sections.Add(new(new XElement(Number + "number-style", new XElement(Number + "text", "")), false, false));
            conditions = ["value()>0", "value()<=0"];
        }
        bool hasTemporal = sections.Any(section => section.TemporalKind != OdsTemporalValueKind.None);
        // 日期/时间根必需字段，纯文字段不能仅改根名；含时间语义时也把文字根纳入跨类规划。
        XName[] kinds = sections.Where(section => section.HasNumber || hasTemporal).Select(section => section.Definition.Name).Distinct().ToArray();
        OdsTemporalValuePlan? temporalPlan = hasTemporal ? new(sections, conditions) : null;
        if (kinds.Length > 1)
        {
            OdsDataFormat mixed = OdsMixedNumericFormatConverter.Register(sections, conditions, register);
            return mixed with { TextName = textSection is null ? null : register(textSection.Definition), TemporalPlan = temporalPlan };
        }
        XName rootName = kinds.FirstOrDefault() ?? Number + "number-style";
        foreach (OdsNumericFormatSection section in sections) section.Definition.Name = rootName;
        XElement root = sections[^1].Definition;
        for (int index = 0; index < sections.Count - 1; index++)
        {
            XElement child = sections[index].Definition;
            child.Add(new XAttribute(Style + "volatile", "true")); string target = register(child);
            root.Add(new XElement(Style + "map", new XAttribute(Style + "condition", conditions[index]), new XAttribute(Style + "apply-style-name", target)));
        }
        return new(register(root), textSection is null ? null : register(textSection.Definition)) { TemporalPlan = temporalPlan };
    }

    /// <summary>构造不固定小数位的General；隐式回退只继承区域，条件正文缺省则还保留该段颜色和条件。</summary>
    private static OdsNumericFormatSection General(OdsNumericFormatSection source, bool preserveCondition)
    {
        XElement definition = new(Number + "number-style", source.Definition.Attributes().Where(attribute => attribute.Name.Namespace == Number
            && attribute.Name.LocalName is "language" or "country" or "script" or "rfc-language-tag"));
        if (preserveCondition && source.Definition.Element(Style + "text-properties") is XElement properties) definition.Add(new XElement(properties));
        definition.Add(new XElement(Number + "number"));
        return new(definition, true, false) { Condition = preserveCondition ? source.Condition : null };
    }

    /// <summary>只分割未引用且不在括号指令中的分号；保留转义原码，拒绝残缺引号/转义/嵌套指令。</summary>
    private static List<string>? Split(string code)
    {
        List<string> sections = []; int start = 0; bool quoted = false, bracket = false;
        for (int index = 0; index < code.Length; index++)
        {
            char item = code[index];
            if (item == '\\') { if (++index >= code.Length) return null; continue; }
            if (item == '"') { quoted = !quoted; continue; }
            if (quoted) continue;
            if (item == '[') { if (bracket) return null; bracket = true; }
            else if (item == ']') { if (!bracket) return null; bracket = false; }
            else if (item == ';' && !bracket) { sections.Add(code[start..index]); start = index + 1; }
        }
        if (quoted || bracket) return null;
        sections.Add(code[start..]); return sections;
    }
}
