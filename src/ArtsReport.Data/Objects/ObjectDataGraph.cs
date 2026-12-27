using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using ArtsReport.Core;

namespace ArtsReport.Data;

/// <summary>具体强类型业务序列的对象图计划：注册只发现类型，解析时按启用分支一次遍历并生成行出现身份。</summary>
/// <remarks>当前为JIT的Data层接口，不是完整FastReport层级注册门面，也不保证裁剪后未知业务成员仍保留。使用CreateDataSources/CreateRelations装配模板，并把所有源绑定到本实例；源默认禁用，宿主明确启用需要的表。</remarks>
public sealed partial class ObjectDataGraph : IReportObjectDataBatch, IReportObjectDataBatchPreflight
{
    /// <summary>生成的当前行身份字段；每次解析内唯一，业务字段不得使用__ArtsReport保留前缀。</summary>
    public const string RowIdentityField = ReportObjectGraphIdentity.RowIdentityField;

    /// <summary>生成的父行出现身份字段；不使用业务自然键或对象引用合并重复记录。</summary>
    public const string ParentIdentityField = ReportObjectGraphIdentity.ParentIdentityField;

    private const string ReservedPrefix = "__ArtsReport";
    private readonly IEnumerable _source;
    private readonly Node[] _nodes;
    private readonly int _maximumRows;

    /// <summary>仅保存宿主根序列和不可变类型计划，不创建业务行缓存或获得宿主对象所有权。</summary>
    private ObjectDataGraph(IEnumerable source, Node[] nodes, int maximumRows)
    {
        _source = source; _nodes = nodes; _maximumRows = maximumRows;
    }

    /// <summary>创建有界对象图计划，不枚举根或子序列、不调用getter；支持具体复杂属性包裹的集合，复杂对象不生成虚假中间表。</summary>
    /// <param name="source">明确泛型元素类型的业务序列；不以首行猜测类型，空序列也能发现。</param>
    /// <param name="rootName">根注册路径；后代ReferenceName用点分属性路径，内部Name由GetDataSourceName查询，不自行拼接。</param>
    /// <param name="maximumDepth">本计划属性发现深度，根为1，复杂属性与集合均消耗一层，范围1到16；不代表商业完整maxNestingLevel语义。</param>
    /// <param name="maximumRows">单次解析包含内部祖先在内的行出现次数上限，默认100000，超限失败而不截断成功。</param>
    /// <returns>可绑定到多个数据源的提供者，最多256数据源节点与4096类型路径；下一次Resolve重新读取数据。</returns>
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Automatic graph discovery explicitly rejects hosts without dynamic code; unknown DTO metadata must be preserved by JIT hosts.")]
    public static ObjectDataGraph Create(IEnumerable source, string rootName, int maximumDepth = 3, int maximumRows = 100000)
    {
        ArgumentNullException.ThrowIfNull(source); ArgumentException.ThrowIfNullOrWhiteSpace(rootName);
        if (source is IDictionary) throw new ReportDataSourceException("自动对象图不能把根字典当作业务行序列，请使用显式批次投影。");
        if (maximumDepth is < 1 or > 16) throw new ArgumentOutOfRangeException(nameof(maximumDepth), "对象图发现深度必须为1到16。");
        if (maximumRows < 1) throw new ArgumentOutOfRangeException(nameof(maximumRows), "对象图行数上限必须为正数。");
        if (!RuntimeFeature.IsDynamicCodeSupported) throw new ReportDataSourceException("无动态代码宿主不能自动发现未知业务对象图，请使用显式对象批次/字段字典。");
        Type? row = source is string ? typeof(string) : ObjectDataSchema.GetRowType(source.GetType());
        List<Node> nodes = [];
        new Discovery(nodes).Discover(rootName, RequireRowType(row), maximumDepth, null);
        return new(source, nodes.ToArray(), maximumRows);
    }

    /// <summary>返回独立数据源定义，默认全部禁用；可修改字段/启用状态而不改写本计划，必须保留生成身份字段且不得为它配置计算表达式。</summary>
    public IReadOnlyList<ReportDataSource> CreateDataSources() => _nodes.Select(node => new ReportDataSource
    {
        Name = node.Name, Alias = node.ReferenceName, ReferenceName = node.ReferenceName, Enabled = false, Kind = ReportDataSourceKind.Object,
        Fields = node.Fields.Select(field => new ReportDataField { Name = field.Name, DataType = field.DataType, Enabled = field.Enabled }).ToList(),
    }).ToArray();

    /// <summary>返回独立父子关系定义，使用生成身份而非业务自然键；严格业务子带须明确设置返回关系的Name。</summary>
    public IReadOnlyList<ReportDataRelation> CreateRelations() => _nodes.Where(node => node.Parent is not null).Select(CreateRelation).ToArray();

    /// <summary>仅校验拟提交的完整字段/关系定义，不枚举业务数据；注册层可临时启用全部源/关系检查结构，提交时仍保持原启用状态。</summary>
    /// <param name="sources">本计划映射后的完整源定义；不能用其他注册域替代所需祖先。</param>
    /// <param name="relations">拟提交关系，包含稳定生成关系引用。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public void ValidateRegistration(IReadOnlyList<ReportDataSource> sources, IReadOnlyList<ReportDataRelation> relations, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sources); ArgumentNullException.ThrowIfNull(relations);
        Validate(new(sources, new(), relations), cancellationToken);
    }

    /// <summary>为从平面绑定迁移到图准备字段：原集合列以禁用副本保留，其余字段对象复用；不修改输入字段或读取业务值。</summary>
    /// <param name="source">本计划内部Name对应的拟提交字段列表。</param>
    /// <returns>独立列表，退役集合列不再作为普通字段读取，避免执行禁用/旧集合getter。</returns>
    public IReadOnlyList<ReportDataField> PrepareRegistrationFields(ReportDataSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        Node node = _nodes.SingleOrDefault(node => string.Equals(node.Name, source.Name, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException("字段源不属于当前对象图计划。", nameof(source));
        return source.Fields.Select(field =>
        {
            if (!field.Enabled || !string.IsNullOrWhiteSpace(field.Expression)) return field;
            var reader = new ObjectDataSourceResolver.SelectedRowReader(new() { Name = source.Name, Fields = [field] }, CancellationToken.None);
            if (!HasCollectionMember(node, reader)) return field;
            return new ReportDataField
            {
                Name = field.Name, Alias = field.Alias, ReferenceName = field.ReferenceName, DisplayName = field.DisplayName,
                DataType = field.DataType, Path = field.Path, Expression = field.Expression, Enabled = false,
            };
        }).ToArray();
    }

    /// <summary>按稳定注册路径取得内部源名称，供Band.DataSourceName及SetObjectBatch绑定使用；未知路径明确失败。</summary>
    /// <param name="referenceName">CreateDataSources中返回的ReferenceName，例如Orders.Lines。</param>
    /// <returns>不含点号的内部源名称；生成名是实现细节，宿主不应自行编码。</returns>
    public string GetDataSourceName(string referenceName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(referenceName);
        return _nodes.SingleOrDefault(node => string.Equals(node.ReferenceName, referenceName, StringComparison.OrdinalIgnoreCase))?.Name
            ?? throw new ReportDataSourceException("对象图中不存在指定注册路径。");
    }

    /// <summary>生成稳定、无点号且不因同名属性路径替换而碰撞的内部关系名称。</summary>
    private static string RelationName(Node node) => ReportObjectGraphIdentity.GetRelationReferenceName(node.ReferenceName);

    /// <summary>每次返回新定义，不把可变模型关系保存在计划中。</summary>
    private static ReportDataRelation CreateRelation(Node node) =>
        ReportObjectGraphIdentity.CreateRelation(node.Parent!.Name, node.Name, node.ReferenceName);
}
