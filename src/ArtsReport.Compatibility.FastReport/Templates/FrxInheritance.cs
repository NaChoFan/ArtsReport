#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace ArtsReport.Compatibility.FastReport;

/// <summary>将显式提供的单级 FRX 父子模板合为独立模板。不会读取 BaseReport 路径、下载资源或执行脚本。</summary>
public static class FrxInheritance
{
    /// <summary>按同层唯一名称合并继承项。生成的副本不再随父模板变化，应另存为新文件。</summary>
    /// <param name="childXml">根节点为 inherited 的子模板 XML。</param>
    /// <param name="baseFileName">手工选择的父模板文件名，不包含目录。</param>
    /// <param name="baseXml">独立父模板 XML，不允许继续继承。</param>
    /// <returns>根节点为 Report 的独立 FRX 正文。</returns>
    /// <exception cref="InvalidDataException">文件名、节点顺序或继承关系无法安全对应。</exception>
    /// <exception cref="XmlException">输入不是有效 XML 或包含 DTD。</exception>
    public static string Expand(string childXml, string baseFileName, string baseXml)
    {
        var child = ReadRoot(childXml);
        if (child.Name != "inherited" || string.IsNullOrWhiteSpace(baseFileName) ||
            baseFileName.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || !baseFileName.EndsWith(".frx", StringComparison.OrdinalIgnoreCase) ||
            (string?)child.Attribute("BaseReport") != baseFileName)
            throw new InvalidDataException("子模板 BaseReport 必须与所选父模板文件名一致，不能包含路径。");
        var parent = ReadRoot(baseXml);
        if (parent.Name != "Report" || parent.Attribute("BaseReport") != null || parent.Descendants("inherited").Any())
            throw new InvalidDataException("父模板必须是独立的 Report，仅支持单级继承。");
        Merge(parent, child, 0);
        if (parent.Descendants("inherited").Any()) throw new InvalidDataException("新增节点中包含未解析的继承项。");
        return parent.ToString();
    }

    /// <summary>对父子模板使用相同的有界 XML 读取选项，不处理外部实体。</summary>
    /// <param name="text">已经由调用方读入的 XML 正文。</param>
    /// <returns>独立的根节点。</returns>
    private static XElement ReadRoot(string text)
    {
        using var input = new StringReader(text.TrimStart('\uFEFF'));
        using var reader = XmlReader.Create(input, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 20971520,
        });
        return XElement.Load(reader);
    }

    /// <summary>反向遍历子模板，在相邻继承项之前插入新节点。仅匹配原有节点，不把本次新增的同名对象当作父节点。</summary>
    /// <param name="parent">父模板副本中的目标元素。</param>
    /// <param name="delta">子模板覆盖的属性和子节点。</param>
    /// <param name="depth">继承覆盖的递归层级，最多 64 层。</param>
    private static void Merge(XElement parent, XElement delta, int depth)
    {
        if (depth > 64) throw new InvalidDataException("继承节点超过 64 层。");
        foreach (var attr in delta.Attributes())
            if (depth != 0 || attr.Name != "BaseReport") parent.SetAttributeValue(attr.Name, attr.Value);
        var original = parent.Elements().ToArray();
        int position = original.Length;
        XElement? anchor = null;
        foreach (var node in delta.Elements().Reverse())
        {
            XElement[] matches = Array.Empty<XElement>();
            if (node.Name == "inherited")
            {
                string? name = (string?)node.Attribute("Name");
                matches = original.Where(item => (string?)item.Attribute("Name") == name).Take(2).ToArray();
                if (string.IsNullOrWhiteSpace(name) || matches.Length != 1)
                    throw new InvalidDataException($"继承对象 {name} 缺少唯一的同级父模板节点。");
            }
            else if (depth == 0 && (node.Name == "Dictionary" || node.Name == "Styles" || node.Name == "ScriptText"))
            {
                matches = original.Where(item => item.Name == node.Name).Take(2).ToArray();
                if (matches.Length > 1 || (matches.Length == 1 && node.Name == "ScriptText"))
                    throw new InvalidDataException($"无法自动合并重复的 {node.Name}。");
            }
            if (matches.Length == 0)
            {
                var added = new XElement(node);
                if (anchor == null) parent.Add(added);
                else anchor.AddBeforeSelf(added);
                anchor = added;
                continue;
            }
            anchor = matches[0];
            int ordinal = Array.IndexOf(original, anchor);
            if (ordinal >= position) throw new InvalidDataException("继承项重复或已有项被重新排序。");
            position = ordinal;
            Merge(anchor, node, depth + 1);
        }
    }
}
