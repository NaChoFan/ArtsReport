using System.Text.RegularExpressions;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>显式、单次加载内的原生业务层级迁移；先完整规划再改XML，不执行业务类型或脚本。</summary>
    private sealed class BusinessObjectConversion(XElement root, ReportLoadOptions options, CancellationToken cancellationToken)
    {
        private readonly List<BusinessNode> _nodes = [];
        private readonly List<(XAttribute Attribute, string Value)> _attributes = [];
        private readonly Dictionary<string, BusinessNode> _qualifiers = new(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> ExpressionAttributes = new(StringComparer.Ordinal)
        {
            "Text", "Expression", "Filter", "Condition", "DataColumn", "CategoryExpression", "ValueExpression",
            "RowExpression", "ColumnExpression", "ImageSourceExpression", "CheckedExpression", "Label", "Value",
        };

        public void Apply()
        {
            cancellationToken.ThrowIfCancellationRequested();
            var elements = root.Elements("Dictionary").SelectMany(dictionary => dictionary.Descendants("BusinessObjectDataSource")).ToArray();
            if (!elements.Any(element => element.Ancestors("BusinessObjectDataSource").Any())) return;
            if (elements.Length > 256) throw Error(elements[0], "业务对象源超过256个，不能无限展开。");
            if (root.Elements("ScriptText").Any(element => !string.IsNullOrWhiteSpace(element.Value))
                || root.DescendantsAndSelf().Attributes().Any(attribute => attribute.Name.LocalName.EndsWith("Event", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(attribute.Value)))
                throw Error(root, "层级迁移尚不支持脚本及具名事件，请保留原模板。");
            foreach (XElement element in elements) AddNode(element);
            PlanBands();
            PlanExpressions();
            // 此前只有不可变计划；任何失败不修改XML。原节点移动保留源行列，既有严格组件审计继续执行。
            foreach (var change in _attributes) change.Attribute.Value = change.Value;
            foreach (var relation in _bandRelations) relation.Band.Add(relation.Relation);
            foreach (var node in _nodes)
            {
                node.Element.SetAttributeValue("Alias", GetString(node.Element, "Alias") ?? node.OriginalName);
                node.Element.SetAttributeValue("Name", node.Name);
                node.Element.SetAttributeValue("ReferenceName", node.Reference);
                node.Element.Add(IdentityColumn(ReportObjectGraphIdentity.RowIdentityField));
                if (node.Parent is null) continue;
                node.Element.Add(IdentityColumn(ReportObjectGraphIdentity.ParentIdentityField));
                var relation = ReportObjectGraphIdentity.CreateRelation(node.Parent.Name, node.Name, node.Reference);
                XElement dictionary = node.Element.Ancestors("Dictionary").Single();
                dictionary.Add(new XElement("Relation", new XAttribute("Name", relation.Name), new XAttribute("ReferenceName", relation.ReferenceName),
                    new XAttribute("ParentDataSource", relation.ParentDataSourceName), new XAttribute("ChildDataSource", relation.ChildDataSourceName),
                    new XAttribute("ParentColumns", relation.ParentColumns), new XAttribute("ChildColumns", relation.ChildColumns)));
            }
            // 先计算好所属Dictionary，逐个提升，不因移动父源而丢掉后代。
            foreach (var node in _nodes.Where(node => node.Parent is not null))
            {
                XElement dictionary = node.Element.Ancestors("Dictionary").Single();
                node.Element.Remove(); dictionary.Add(node.Element);
            }
        }

        private void AddNode(XElement element)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string originalName = GetString(element, "Name") ?? "";
            XElement? parentElement = element.Ancestors("BusinessObjectDataSource").FirstOrDefault();
            var parent = _nodes.SingleOrDefault(node => ReferenceEquals(node.Element, parentElement));
            string reference = GetBusinessObjectReferenceName(element) ?? originalName;
            if (string.IsNullOrWhiteSpace(originalName) || string.IsNullOrWhiteSpace(reference)
                || _nodes.Any(node => string.Equals(node.OriginalName, originalName, StringComparison.OrdinalIgnoreCase) || string.Equals(node.Reference, reference, StringComparison.OrdinalIgnoreCase)))
                throw Error(element, "业务源名称/注册路径为空、重复或超过16层。");
            string name = ReportObjectGraphIdentity.GetDataSourceName(reference, parent is null);
            int depth = parent is null ? 1 : parent.Depth + element.AncestorsAndSelf().TakeWhile(ancestor => !ReferenceEquals(ancestor, parent.Element)).Count();
            string expectedReference = parent is null ? reference : parent.Reference + "." + string.Join('.',
                element.AncestorsAndSelf().TakeWhile(ancestor => !ReferenceEquals(ancestor, parent.Element)).Reverse()
                    .Select(member => string.IsNullOrWhiteSpace(GetString(member, "PropName")) ? GetString(member, "Name") : GetString(member, "PropName")));
            if (depth > 16 || _nodes.Any(node => string.Equals(node.Name, name, StringComparison.OrdinalIgnoreCase))
                || root.Elements("Dictionary").Descendants().Any(other => !ReferenceEquals(other, element) && other.Name.LocalName.EndsWith("DataSource", StringComparison.Ordinal)
                    && (string.Equals(GetString(other, "Name"), originalName, StringComparison.OrdinalIgnoreCase)
                        || (other.Name.LocalName != "BusinessObjectDataSource" && string.Equals(GetString(other, "Name"), name, StringComparison.OrdinalIgnoreCase)))))
                throw Error(element, "业务源层级超限或源名称与其他数据源冲突。");
            if (parent is not null && !string.Equals(reference, expectedReference, StringComparison.Ordinal))
                throw Error(element, "子源显式ReferenceName不属于实际父源，不能推测关联。");
            if (root.Descendants("Relation").Any(relation => string.Equals(GetString(relation, "Name"), ReportObjectGraphIdentity.GetRelationReferenceName(reference), StringComparison.OrdinalIgnoreCase)
                || string.Equals(GetString(relation, "ReferenceName"), ReportObjectGraphIdentity.GetRelationReferenceName(reference), StringComparison.OrdinalIgnoreCase)))
                throw Error(element, "原模板已占用生成关系的保留引用。");
            var fields = EnumerateColumns(element, null).ToArray();
            if (fields.Any(field => (GetString(field.Column, "Name") ?? "").StartsWith("__ArtsReport", StringComparison.OrdinalIgnoreCase))
                || fields.GroupBy(field => GetString(field.Column, "Name"), StringComparer.OrdinalIgnoreCase).Any(group => group.Count() > 1))
                throw Error(element, "原生字段占用保留身份域或字段名称重复，不能静默覆盖。");
            Dictionary<string, string> fieldNames = new(StringComparer.OrdinalIgnoreCase);
            foreach (var field in fields)
            {
                string fieldName = GetString(field.Column, "Name") ?? "";
                string displayPath = string.Join('.', field.Column.AncestorsAndSelf().TakeWhile(ancestor => !ReferenceEquals(ancestor, element)).Reverse()
                    .Select(ancestor => GetString(ancestor, "Alias") ?? GetString(ancestor, "Name")));
                AddField(displayPath, fieldName); AddField(fieldName, fieldName); AddField(field.Path, fieldName);
            }
            void AddField(string path, string fieldName)
            {
                if (fieldNames.TryGetValue(path, out string? existing) && existing != fieldName) throw Error(element, "字段别名或属性路径有歧义。");
                fieldNames[path] = fieldName;
            }
            var node = new BusinessNode(element, name, originalName, reference, parent, depth, fieldNames);
            _nodes.Add(node);
            AddQualifier(originalName, node); AddQualifier(reference, node);
            if (parent is null) AddQualifier(GetString(element, "Alias") ?? originalName, node);
            else
            {
                string suffix = string.Join('.', element.AncestorsAndSelf().TakeWhile(ancestor => !ReferenceEquals(ancestor, parent.Element)).Reverse()
                    .Select(member => GetString(member, "Alias") ?? GetString(member, "Name")));
                foreach (string prefix in _qualifiers.Where(pair => ReferenceEquals(pair.Value, parent)).Select(pair => pair.Key).ToArray())
                    AddQualifier(prefix + "." + suffix, node);
            }
        }

        private void AddQualifier(string key, BusinessNode node)
        {
            if (_qualifiers.TryGetValue(key, out var existing) && !ReferenceEquals(existing, node)) throw Error(node.Element, "业务对象层级限定名有歧义。");
            _qualifiers[key] = node;
            if (_qualifiers.Count > 4096) throw Error(node.Element, "业务对象限定名超过4096个。");
        }

        private void PlanBands()
        {
            foreach (XElement band in root.Descendants("DataBand"))
            {
                var node = _nodes.SingleOrDefault(node => node.OriginalName == NormalizeReference(GetString(band, "DataSource")));
                if (node?.Parent is null) continue;
                string? parentName = NormalizeReference(GetString(band.Ancestors("DataBand").FirstOrDefault() ?? new XElement("None"), "DataSource"));
                if (parentName != node.Parent.OriginalName || !string.IsNullOrWhiteSpace(GetString(band, "Relation"))
                    || band.Attributes().Any(attribute => attribute.Name.LocalName.Contains("KeyExpression", StringComparison.Ordinal)))
                    throw Error(band, "业务子带必须直接属于对应父源，不能混用已有关系、自然键或跳过父行。");
                // 缺省属性用规划占位节点承载，提交时再添加，避免预检阶段改动XML。
                var attribute = new XAttribute("Relation", ReportObjectGraphIdentity.GetRelationReferenceName(node.Reference));
                _bandRelations.Add((band, attribute));
            }
        }

        private readonly List<(XElement Band, XAttribute Relation)> _bandRelations = [];

        private void PlanExpressions()
        {
            foreach (XElement element in root.DescendantsAndSelf())
            foreach (XAttribute attribute in element.Attributes())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (attribute.Name.LocalName == "DataSource")
                {
                    var target = _nodes.SingleOrDefault(node => node.OriginalName == NormalizeReference(attribute.Value));
                    if (target is not null) _attributes.Add((attribute, target.Name));
                }
                if (attribute.Name.LocalName == "Text" && GetBool(element, "AllowExpressions", true)
                    && GetString(element, "Brackets") is string delimiter && delimiter != "[,]")
                    throw Error(element, "迁移暂不支持自定义表达式分隔符。");
                bool bareDataColumn = attribute.Name.LocalName == "DataColumn" && !attribute.Value.Contains('[');
                if (!attribute.Value.Contains('[') && !bareDataColumn) continue;
                if (attribute.Name.LocalName == "Text" && (!GetBool(element, "AllowExpressions", true)
                    || element.Ancestors("TableObject").Any(table => !GetBool(table, "AllowExpressions", true)))) continue;
                var source = element.AncestorsAndSelf().FirstOrDefault(ancestor => ancestor.Name.LocalName == "BusinessObjectDataSource");
                if (source is null)
                {
                    var band = element.AncestorsAndSelf("DataBand").FirstOrDefault();
                    string? name = band is null ? null : NormalizeReference(GetString(band, "DataSource"));
                    source = _nodes.SingleOrDefault(node => node.OriginalName == name)?.Element;
                }
                var current = _nodes.SingleOrDefault(node => ReferenceEquals(node.Element, source));
                string Rewrite(string code) => ReportTextExpressionParser.RewriteCode(code, segment => Regex.Replace(segment, @"\[([^\[\]]+)\]", match =>
                {
                    var candidate = _qualifiers.Where(pair => match.Groups[1].Value.StartsWith(pair.Key + ".", StringComparison.OrdinalIgnoreCase)).OrderByDescending(pair => pair.Key.Length).FirstOrDefault();
                    if (candidate.Value is null) return match.Value;
                    if (!ExpressionAttributes.Contains(attribute.Name.LocalName)) throw Error(element, "尚未识别该属性中的业务字段表达式，不能遗漏迁移。");
                    if (attribute.Name.LocalName == "Text" && GetString(element, "Brackets") is string brackets && brackets != "[,]") throw Error(element, "迁移暂不支持自定义表达式分隔符。");
                    string field = match.Groups[1].Value[(candidate.Key.Length + 1)..];
                    if (!candidate.Value.Fields.TryGetValue(field, out string? mappedField)) throw Error(element, "业务层级表达式字段未在原字典中唯一声明。");
                    List<string> navigation = [];
                    var cursor = current;
                    while (cursor is not null && !ReferenceEquals(cursor, candidate.Value))
                    {
                        cursor = cursor.Parent;
                        if (cursor is not null) navigation.Add(cursor.Name);
                    }
                    if (cursor is null) throw Error(element, "字段不属于当前行或其祖先；跨集合/无数据带上下文的引用尚不能迁移。");
                    navigation.Add(mappedField);
                    return "[Fields." + string.Join('.', navigation) + "]";
                }, RegexOptions.CultureInvariant));
                string value = attribute.Name.LocalName == "Text"
                    ? ReportTextExpressionParser.Replace(attribute.Value, "[", "]", expression => Rewrite("[" + expression.InnerText + "]"))
                    : Rewrite(bareDataColumn ? "[" + attribute.Value + "]" : attribute.Value);
                if (bareDataColumn && value == "[" + attribute.Value + "]") value = attribute.Value;
                if (value != attribute.Value) _attributes.Add((attribute, value));
            }
        }

        private static XElement IdentityColumn(string name) => new("Column", new XAttribute("Name", name), new XAttribute("DataType", "System.Int64"), new XAttribute("Enabled", false));

        private static ReportTemplateSerializationException Error(XElement element, ReportLoadOptions options, string message)
        {
            ReportUnsupported(element, options, "FRX_BUSINESS_OBJECT_CONVERSION_UNSUPPORTED", message);
            var diagnostic = options.Diagnostics.Last();
            return new($"{diagnostic.Code}：{diagnostic.Path}（第 {diagnostic.Line} 行，第 {diagnostic.Column} 列）。{message}");
        }

        private ReportTemplateSerializationException Error(XElement element, string message) => Error(element, options, message);

        private sealed record BusinessNode(XElement Element, string Name, string OriginalName, string Reference, BusinessNode? Parent, int Depth, Dictionary<string, string> Fields);
    }
}
