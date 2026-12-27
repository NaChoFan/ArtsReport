using System.Xml.Linq;
using ArtsReport.Layout;

namespace ArtsReport.Compatibility.FastReport.Prepared;

/// <summary>独立保存准备完成的大纲树，不推测商业文件的原生 outline 分区，不重新解释组件表达式。</summary>
internal static class FpxOutlineSnapshot
{
    internal const string Section = "ArtsReport.Outlines";
    private const string Entry = "Item";
    private static readonly HashSet<string> SectionAttributes = new(StringComparer.Ordinal);
    private static readonly HashSet<string> EntryAttributes = new(StringComparer.Ordinal)
    {
        "Text", "PageNumber", "Top", "Bookmark", "Printable", "Exportable",
    };

    /// <summary>按最终顺序写出所有层级，保留同名、同页和不同用途的大纲节点。没有大纲时不创建分区。</summary>
    /// <param name="outlines">当前文档已经求值的大纲。</param>
    /// <param name="budget">与页面、图片共同使用的写入预算及取消令牌。</param>
    /// <returns>根节点下的独立分区，空大纲返回空引用。</returns>
    /// <exception cref="InvalidDataException">嵌套过深、节点过多或大纲位置无效。</exception>
    internal static XElement? Write(List<LayoutOutlineNode> outlines, FpxReadBudget budget)
    {
        if (outlines.Count == 0) return null;
        var section = new XElement(Section);
        FpxPreparedLayoutWriter.Count(section, 2, budget);
        Append(section, outlines, 3, budget);
        return section;
    }

    /// <summary>每层在递归前核算完整节点，循环引用也会在超过默认 XML 深度时终止，不触及宿主流。</summary>
    /// <param name="parent">当前大纲分区或父项。</param>
    /// <param name="nodes">有序的直接子项。</param>
    /// <param name="depth">这些子项对应的 XML 元素深度，文档根为一。</param>
    /// <param name="budget">包含取消检查的共享节点和字符预算。</param>
    /// <exception cref="InvalidDataException">位置非法或超过预算。</exception>
    private static void Append(XElement parent, List<LayoutOutlineNode> nodes, int depth, FpxReadBudget budget)
    {
        foreach (LayoutOutlineNode node in nodes)
        {
            budget.CancellationToken.ThrowIfCancellationRequested();
            var item = new XElement(Entry, new XAttribute("Text", node.Text), new XAttribute("PageNumber", node.PageNumber),
                FpxPreparedLayoutWriter.A("Top", node.Top));
            if (node.Bookmark is not null) item.SetAttributeValue("Bookmark", node.Bookmark);
            if (!node.Printable) item.SetAttributeValue("Printable", false);
            if (!node.Exportable) item.SetAttributeValue("Exportable", false);
            FpxPreparedLayoutWriter.Count(item, depth, budget);
            Append(item, node.Children, depth + 1, budget);
            parent.Add(item);
        }
    }

    /// <summary>仅恢复已由结构读取器按共享限额展开的自有分区，拒绝未知字段，避免再次保存时静默丢失目录。</summary>
    /// <param name="section">未使用源对象别名的产品大纲分区，缺省时不更改布局。</param>
    /// <param name="layout">已恢复全部物理页但尚未向宿主发布的布局。</param>
    /// <param name="token">当前恢复操作的取消令牌。</param>
    /// <exception cref="InvalidDataException">节点结构、目标位置或输出标志不合法。</exception>
    internal static void Restore(FpxPreparedXmlNode? section, ReportLayoutDocument layout, CancellationToken token)
    {
        if (section is null) return;
        FpxValues.Attributes(section, SectionAttributes);
        ReadChildren(section, layout.Outlines, layout.Pages.Count, token);
    }

    /// <summary>逐项检查实际物理页码及有限毫米坐标，只恢复最终文字，不执行脚本或打开链接。</summary>
    /// <param name="parent">已通过结构深度和数量限制的父节点。</param>
    /// <param name="output">保存结果的有序子列表。</param>
    /// <param name="pageCount">文档的实际物理页数，与分组重置的逻辑页码无关。</param>
    /// <param name="token">每个节点恢复前检查的取消令牌。</param>
    /// <exception cref="InvalidDataException">大纲属性缺失、指向不存在的页或含未知内容。</exception>
    private static void ReadChildren(FpxPreparedXmlNode parent, List<LayoutOutlineNode> output, int pageCount, CancellationToken token)
    {
        foreach (FpxPreparedXmlNode node in parent.Children)
        {
            token.ThrowIfCancellationRequested();
            FpxValues.Attributes(node, EntryAttributes);
            if (node.TypeName != Entry || FpxValues.Text(node, "Text") is not string text || FpxValues.Text(node, "Top") is null)
                throw FpxDiagnostics.At("FPX产品大纲节点无效或缺少文字和位置", node);
            int pageNumber = FpxSnapshotMetadata.PageNumber(node, "PageNumber", 0);
            if (pageNumber < 1 || pageNumber > pageCount)
                throw FpxDiagnostics.At("FPX产品大纲目标页不存在", node);

            var item = new LayoutOutlineNode
            {
                Text = text,
                PageNumber = pageNumber,
                Top = FpxValues.Number(node, "Top", 0),
                Bookmark = FpxValues.Text(node, "Bookmark"),
                Printable = FpxValues.Boolean(node, "Printable", true),
                Exportable = FpxValues.Boolean(node, "Exportable", true),
            };
            ReadChildren(node, item.Children, pageCount, token);
            output.Add(item);
        }
    }
}
