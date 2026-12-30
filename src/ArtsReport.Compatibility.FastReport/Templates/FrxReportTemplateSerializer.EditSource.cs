using System.Xml;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>保存同一编辑会话的原文及其导入投影。模板的扩展 XML 只能来自已成功解析的原文件，不能由业务数据提供。</summary>
    internal sealed class EditSource
    {
        private readonly string _source;
        private readonly XElement _before;
        private readonly Dictionary<string, string> _componentNames;

        /// <summary>获取当前会话是否保留了原生高级矩阵节点，便于在变更产品配置时引导另存可编辑副本。</summary>
        internal bool HasNativeAdvancedMatrix { get; private init; }

        /// <summary>有导入诊断或原生编辑器时间戳时保留原树。无扩展的旧模型继续按设计器表名规范写出。</summary>
        /// <param name="source">已经通过 FRX 读取器检查的模板正文。</param>
        /// <param name="report">尚未编辑的设计模型。</param>
        /// <param name="hasDiagnostics">是否有未完整映射的原生内容。</param>
        /// <param name="components">设计器按文档层级枚举的画布组件。</param>
        /// <returns>所有撤销节点共享的只读基线，纯模型模板无需额外副本。</returns>
        internal static EditSource? Capture(string source, ReportDocument report, bool hasDiagnostics, IEnumerable<ReportComponent> components)
        {
            using var input = new StringReader(source.TrimStart('\uFEFF'));
            using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            reader.MoveToContent();
            return hasDiagnostics || reader.GetAttribute("ReportInfo.Created") is not null ||
                reader.GetAttribute("ReportInfo.Modified") is not null ? new EditSource(source, report, components)
                {
                    HasNativeAdvancedMatrix = report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).OfType<MatrixObject>().Any()
                        && reader.ReadToDescendant("AdvMatrixObject"),
                } : null;
        }

        /// <summary>仅在打开时冻结一次投影，所有撤销节点共享只读基线。</summary>
        /// <param name="source">已经通过 FRX 读取器检查的模板正文。</param>
        /// <param name="report">完成字典和表名解析，尚未由设计器修改的模型。</param>
        /// <param name="components">仅记录唯一组件的稳定标识与原名，不保留活动模型或数据引用。</param>
        private EditSource(string source, ReportDocument report, IEnumerable<ReportComponent> components)
        {
            _source = source;
            _before = MapReportElement(report);
            _componentNames = components.GroupBy(item => item.Name).Where(group => group.Count() == 1)
                .ToDictionary(group => group.Single().Id, group => group.Key);
        }

        /// <summary>按原始已导入文件重新证明列表求和。检查当前脚本与原件一致，避免把之后添加的脚本一并移除。</summary>
        /// <param name="report">当前仍在编辑的文档，不在此方法内改动。</param>
        /// <param name="converted">仅供严格复核的无脚本原件副本。</param>
        /// <param name="method">已验证的唯一求和函数名，供清理模型中的原生数值格原型。</param>
        /// <returns>完整脚本、全部调用和引用字段均经过验证且源码未变化时为真。</returns>
        internal bool TryPrepareStaticSum(ReportDocument report, out XDocument? converted, out string method)
        {
            converted = null;
            method = string.Empty;
            using var input = new StringReader(_source.TrimStart('\uFEFF'));
            using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var original = XDocument.Load(reader);
            if (original.Root?.Element("ScriptText")?.Value != report.ScriptCode
                || !TryConvertAdvancedListSum(original, out converted)) return false;
            method = ReadStaticListSum(original.Descendants("AdvMatrixObject").First())!;
            return true;
        }

        /// <summary>将模型发生变化的部分写回原树副本，不会用重新生成的默认值覆盖未修改的原生属性、脚本和扩展节点。</summary>
        /// <param name="serialized">按当前模型生成并通过常规写出校验的 FRX。</param>
        /// <param name="components">当前画布组件，按稳定标识区分改名与删除后新增。</param>
        /// <returns>带原生扩展的 FRX 正文。模型未修改时保持原文。</returns>
        /// <exception cref="ReportTemplateSerializationException">已修改的节点找不到唯一的原始位置。</exception>
        internal string Merge(string serialized, IEnumerable<ReportComponent> components)
        {
            XElement after = XElement.Parse(serialized.TrimStart('\uFEFF'));
            if (XNode.DeepEquals(_before, after)) return _source;
            var document = XDocument.Parse(_source.TrimStart('\uFEFF'), LoadOptions.PreserveWhitespace);
            var renamed = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var component in components)
                if (_componentNames.TryGetValue(component.Id, out var previous) && component.Name != previous)
                    renamed[previous] = component.Name;
            ApplyChanges(document.Root!, _before, after, renamed);
            // XML 声明必须与调用方保存的 UTF-8 编码一致，避免 StringWriter 生成 UTF-16 声明。
            return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" + document.ToString(SaveOptions.DisableFormatting);
        }

        /// <summary>按父节点作用域对照导入和导出投影。对匿名集合只在元素顺序可对应时按序号定位。</summary>
        /// <param name="source">本次保存的原文副本节点。</param>
        /// <param name="before">打开时的规范化投影。</param>
        /// <param name="after">准备保存的规范化投影。</param>
        /// <param name="renamed">本次画布编辑中重命名的唯一组件。</param>
        private static void ApplyChanges(XElement source, XElement before, XElement after, IReadOnlyDictionary<string, string> renamed)
        {
            if (XNode.DeepEquals(before, after)) return;
            foreach (XName key in before.Attributes().Concat(after.Attributes()).Select(a => a.Name).Distinct())
            {
                string? value = (string?)after.Attribute(key);
                if (value != (string?)before.Attribute(key)) source.SetAttributeValue(key, value);
            }
            // 事件指定的首行位置可能不同于原件的 Left。只改左边距或步长时都要成对写入，重开才不会回退到旧事件初值。
            if (source.Name == "TextObject" && before.Attribute("BeforePrintEvent") is not null &&
                after.Attribute("ArtsReport.RowStepX") is { } step &&
                (step.Value != (string?)before.Attribute("ArtsReport.RowStepX") ||
                    (string?)after.Attribute("Left") != (string?)before.Attribute("Left")))
            {
                source.SetAttributeValue("Left", (string?)after.Attribute("Left"));
                source.SetAttributeValue("ArtsReport.RowStepX", step.Value);
            }
            if (!before.HasElements && !after.HasElements)
            {
                if (before.Value != after.Value) source.Value = after.Value;
                return;
            }

            var previous = before.Elements().ToList();
            var original = source.Elements().ToList();
            var updated = after.Elements().ToList();
            var mapped = new Dictionary<XElement, XElement>();
            foreach (XElement child in previous)
            {
                XElement? next = child.Name.LocalName.EndsWith("Object", StringComparison.Ordinal) &&
                    child.Attribute("Name") is { } name && renamed.TryGetValue(name.Value, out string? newName)
                    ? updated.FirstOrDefault(item => item.Name == child.Name && (string?)item.Attribute("Name") == newName)
                    : FindPeer(child, updated);
                XElement? target = FindPeer(child, original);
                if (next is not null) updated.Remove(next);
                if (target is not null) original.Remove(target);
                if (next is not null && target is not null)
                {
                    ApplyChanges(target, child, next, renamed);
                    mapped[next] = target;
                }
                else if (target is not null)
                {
                    target.Remove();
                }
                else if (next is not null && !XNode.DeepEquals(child, next))
                {
                    // 字典、样式等空集合可由投影补出。非空投影缺少同源节点时禁止猜测，避免重复写入或覆盖其他对象。
                    if (child.IsEmpty && !child.HasAttributes)
                        updated.Add(next);
                    else
                        throw new ReportTemplateSerializationException($"无法在原 FRX 中定位改动的 {child.Name}（{(string?)child.Attribute("Name")}），请另存 JSON 后检查。");
                }
            }

            // 只在集合本身变化时移动节点。投影可能调整原生带的父子关系及顺序，编辑文字不应触发这种重排。
            if (updated.Count == 0 && before.Elements().Select(Identity).SequenceEqual(after.Elements().Select(Identity))) return;
            XElement? anchor = null;
            foreach (var item in after.Elements().Reverse())
            {
                if (!mapped.TryGetValue(item, out var node))
                {
                    if (!updated.Contains(item)) continue;
                    node = new XElement(item);
                }
                else if (anchor is null || node.ElementsAfterSelf().Contains(anchor))
                {
                    anchor = node;
                    continue;
                }
                else node.Remove();
                if (anchor is null) source.Add(node);
                else anchor.AddBeforeSelf(node);
                anchor = node;
            }
        }

        /// <summary>原生数据表与模型重写的业务对象源可共享名称。其他异名映射仅在同层名称唯一时使用。</summary>
        /// <param name="element">导入投影节点。</param>
        /// <param name="siblings">尚未关联的同层候选。</param>
        /// <returns>同名同类型节点、唯一的异类型命名节点，或空。</returns>
        private static XElement? FindPeer(XElement element, List<XElement> siblings)
        {
            var key = Identity(element);
            XElement? exact = siblings.FirstOrDefault(candidate => Identity(candidate) == key);
            if (exact is not null || key.Name is null) return exact;
            var matches = siblings.Where(sibling => (string?)sibling.Attribute("Name") == key.Name).Take(2).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }

        /// <summary>在单个父节点内以原生元素和 Name 区分对象，匿名节点由同类出现次序补足。</summary>
        /// <param name="node">单个投影或原生节点。</param>
        /// <returns>区分大小写的元素和名称。</returns>
        private static (XName Kind, string? Name) Identity(XElement node) => (node.Name, (string?)node.Attribute("Name"));
    }
}
