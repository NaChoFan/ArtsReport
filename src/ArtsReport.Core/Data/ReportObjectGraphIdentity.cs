using System.Text;

namespace ArtsReport.Core;

/// <summary>对象图的序列化身份契约；仅生成模型元数据，不枚举业务数据或执行属性访问。</summary>
public static class ReportObjectGraphIdentity
{
    /// <summary>当前行出现身份字段；同一业务对象在不同父行下出现仍具有不同身份。</summary>
    public const string RowIdentityField = "__ArtsReportRowId";

    /// <summary>真实父行出现身份字段；不得以相同或空的业务自然键替代。</summary>
    public const string ParentIdentityField = "__ArtsReportParentRowId";

    /// <summary>生成对象图缺省内部源名；简单ASCII根路径原样保留，其余路径编码，避免点号、空格和Unicode显示名破坏字段导航。</summary>
    /// <param name="referenceName">完整稳定注册路径。</param>
    /// <param name="isRoot">是否为根序列；子集合始终使用编码名称。</param>
    /// <returns>与既有Data发现器一致的内部名称，不是用于显示的别名。</returns>
    public static string GetDataSourceName(string referenceName, bool isRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(referenceName);
        bool simple = (char.IsAsciiLetter(referenceName[0]) || referenceName[0] == '_')
            && referenceName.All(character => char.IsAsciiLetterOrDigit(character) || character == '_');
        return isRoot && simple ? referenceName : "__ArtsReportSource_" + Convert.ToHexString(Encoding.UTF8.GetBytes(referenceName));
    }

    /// <summary>从区分大小写的原始注册路径生成稳定关系引用，与既有模板字节约定一致。</summary>
    /// <param name="childReferenceName">子集合完整注册路径，不是显示别名或可改名的内部源名称。</param>
    /// <returns>无点号的保留域关系引用；调用方应保留首次注册的路径拼写。</returns>
    public static string GetRelationReferenceName(string childReferenceName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(childReferenceName);
        return "__ArtsReportRelation_" + Convert.ToHexString(Encoding.UTF8.GetBytes(childReferenceName));
    }

    /// <summary>创建独立的启用关系模型；仅端点名称可随模板改名，稳定引用由注册路径决定。</summary>
    /// <param name="parentDataSourceName">实际父源内部名称，不创建中间包装对象的虚假行。</param>
    /// <param name="childDataSourceName">实际子源内部名称。</param>
    /// <param name="childReferenceName">子集合完整注册路径。</param>
    /// <returns>以生成身份关联的全新关系对象；不持有运行时业务值。</returns>
    public static ReportDataRelation CreateRelation(string parentDataSourceName, string childDataSourceName, string childReferenceName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(parentDataSourceName);
        ArgumentException.ThrowIfNullOrWhiteSpace(childDataSourceName);
        string reference = GetRelationReferenceName(childReferenceName);
        return new()
        {
            Name = reference, ReferenceName = reference,
            ParentDataSourceName = parentDataSourceName, ChildDataSourceName = childDataSourceName,
            ParentColumns = RowIdentityField, ChildColumns = ParentIdentityField,
        };
    }
}
