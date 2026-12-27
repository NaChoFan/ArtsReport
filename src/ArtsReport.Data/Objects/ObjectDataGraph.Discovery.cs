using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using ArtsReport.Core;

namespace ArtsReport.Data;

public sealed partial class ObjectDataGraph
{
    /// <summary>只保存发现期间的类型与路径预算；复杂对象不是数据行，不产生虚假的中间表或身份。</summary>
    private sealed class Discovery(List<Node> nodes)
    {
        private readonly Dictionary<Type, PropertyInfo[]> _properties = [];
        private int _paths;

        /// <summary>生成一个真实序列节点；根和直接/包裹集合共用同一节点、字段和名称规则。</summary>
        [RequiresUnreferencedCode("自动图发现要求保留业务类型公开属性和集合接口。")]
        internal void Discover(string name, Type rowType, int depth, CollectionEdge? edge)
        {
            if (nodes.Count >= 256 || nodes.Any(node => string.Equals(node.ReferenceName, name, StringComparison.OrdinalIgnoreCase)))
                throw new ReportDataSourceException("对象图节点超过256或生成名称存在歧义。");
            PropertyInfo[] properties = Properties(rowType);
            if (properties.Any(property => property.Name.StartsWith(ReservedPrefix, StringComparison.OrdinalIgnoreCase)))
                throw new ReportDataSourceException("业务属性与对象图__ArtsReport保留字段冲突。");
            Type schemaType = ObjectScalarValue.IsScalar(rowType) ? rowType : Nullable.GetUnderlyingType(rowType) ?? rowType;
            var fields = ObjectDataSchema.DiscoverRowFields(schemaType).Where(field =>
                !properties.Any(property => property.Name == field.Name && IsCollection(property.PropertyType))).ToList();
            fields.Add(new() { Name = RowIdentityField, DataType = "System.Int64", Enabled = false });
            if (edge is not null) fields.Add(new() { Name = ParentIdentityField, DataType = "System.Int64", Enabled = false });
            string sourceName = ReportObjectGraphIdentity.GetDataSourceName(name, edge is null);
            Node node = new(sourceName, name, rowType, edge?.Parent, edge?.Properties, properties.ToDictionary(property => property.Name, StringComparer.OrdinalIgnoreCase), fields);
            nodes.Add(node);
            DiscoverBranches(node, rowType, depth - 1, []);
        }

        /// <summary>每个复杂属性和集合都消耗一层；即使不产生子表的类型循环也有独立4096路径预算。</summary>
        [RequiresUnreferencedCode("复杂容器发现要求保留业务类型公开属性。")]
        private void DiscoverBranches(Node parent, Type type, int depth, PropertyInfo[] prefix)
        {
            if (depth <= 0) return;
            foreach (PropertyInfo property in Properties(type))
            {
                if (++_paths > 4096) throw new ReportDataSourceException("对象图类型路径超过4096，不能无限展开复杂属性循环。");
                PropertyInfo[] path = [.. prefix, property];
                if (IsCollection(property.PropertyType))
                {
                    string name = parent.ReferenceName + "." + string.Join('.', path.Select(member => member.Name));
                    Discover(name, RequireRowType(ObjectDataSchema.GetRowType(property.PropertyType)), depth, new(parent, path));
                }
                else if (CanTraverseContainer(property.PropertyType))
                    DiscoverBranches(parent, property.PropertyType, depth - 1, path);
            }
        }

        /// <summary>仅元数据缓存，不保存实例或getter结果；Nullable复杂属性的装箱值按实际底层类型发现。</summary>
        [RequiresUnreferencedCode("业务类型公开属性须由宿主保留。")]
        private PropertyInfo[] Properties(Type type)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            if (ObjectScalarValue.IsScalar(type)) return [];
            if (!_properties.TryGetValue(type, out PropertyInfo[]? properties))
                _properties.Add(type, properties = ObjectRowProperties.GetReadable(type));
            return properties;
        }
    }

    /// <summary>具体复杂业务属性才继续发现；未知object/接口及类型、反射和委托基础设施不猜测结构。</summary>
    private static bool CanTraverseContainer(Type type) => !ObjectScalarValue.IsScalar(type) && IsConcreteRowType(type)
        && !typeof(Delegate).IsAssignableFrom(type) && !typeof(MemberInfo).IsAssignableFrom(type);

    /// <summary>实际父行到集合的完整属性链；复杂中间对象不分配行身份，关联仍指向真实父行。</summary>
    private sealed record CollectionEdge(Node Parent, PropertyInfo[] Properties);
}
