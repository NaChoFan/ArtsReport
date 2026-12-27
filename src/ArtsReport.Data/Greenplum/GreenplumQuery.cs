using System.Data;
using ArtsReport.Core;

namespace ArtsReport.Data.Greenplum;

/// <summary>宿主批准的查询计划。内部定义只由构造器生成，模板中的数据源始终使用独立副本。</summary>
public sealed class GreenplumQuery
{
    private readonly ReportDataSource _definition;

    /// <summary>接收构造器已完成验证的独占定义，后续执行不依赖可修改的模板元数据。</summary>
    /// <param name="databaseName">连接配置后需核对的数据库名称。</param>
    /// <param name="definition">包含只读 SQL 和参数引用的内部定义。</param>
    internal GreenplumQuery(string databaseName, ReportDataSource definition)
    {
        DatabaseName = databaseName;
        _definition = definition;
    }

    /// <summary>获取允许访问的数据库，必须与配置后的连接逐字匹配。</summary>
    public string DatabaseName { get; }

    /// <summary>获取报表内的逻辑连接名称。</summary>
    public string ConnectionName => _definition.ConnectionName!;

    /// <summary>获取报表内的数据源名称。</summary>
    public string SourceName => _definition.Name;

    /// <summary>获取生成的参数化只读语句，供宿主或设计器在连接前展示。</summary>
    public string CommandText => _definition.Query!;

    /// <summary>创建用于 FRX 等模板保存的连接声明。连接字符串和认证配置由宿主控制，永不写入此对象。</summary>
    /// <returns>可独立编辑的无凭据连接定义。</returns>
    public ReportDataConnection CreateConnection() => new()
    {
        Name = ConnectionName, Provider = GreenplumDataSourceResolver.ProviderName,
    };

    /// <summary>复制构造器生成的完整数据源，编辑副本不会修改已授权的语句和参数。</summary>
    /// <returns>可供模板绑定的标准 SQL 数据源。</returns>
    public ReportDataSource CreateDataSource() => new()
    {
        Kind = ReportDataSourceKind.Sql, Name = SourceName, ConnectionName = ConnectionName,
        TableName = _definition.TableName, Query = CommandText,
        Fields = _definition.Fields.Select(field => new ReportDataField
        {
            Name = field.Name, DisplayName = field.DisplayName, DataType = field.DataType,
        }).ToList(),
        Parameters = _definition.Parameters.Select(parameter => new ReportDataParameter
        {
            Name = parameter.Name, DataType = parameter.DataType, Expression = parameter.Expression,
        }).ToList(),
    };

    /// <summary>验证模板引用与宿主批准的连接、查询和参数一致，不允许模板改写条件、默认值或参数方向。</summary>
    /// <param name="source">报表当前请求执行的模板定义。</param>
    /// <returns>全部执行相关元数据与宿主计划相符时返回真。展示别名不参与授权判断。</returns>
    internal bool Matches(ReportDataSource source)
    {
        if (!source.Enabled || source.Kind != ReportDataSourceKind.Sql || source.IsStoredProcedure ||
            source.Name != SourceName || source.ConnectionName != ConnectionName || source.Query != CommandText ||
            source.TableName != _definition.TableName || source.Parameters.Count != _definition.Parameters.Count ||
            source.Fields.Count != _definition.Fields.Count)
            return false;

        for (int index = 0; index < source.Parameters.Count; index++)
        {
            var expected = _definition.Parameters[index];
            var item = source.Parameters[index];
            if (item is null || item.Name != expected.Name || item.DataType != expected.DataType ||
                item.Expression != expected.Expression || item.Direction != ParameterDirection.Input ||
                item.DefaultValue is not null || item.Size != 0 || item.Precision.HasValue || item.Scale.HasValue)
                return false;
        }
        for (int index = 0; index < source.Fields.Count; index++)
        {
            var expected = _definition.Fields[index];
            var item = source.Fields[index];
            if (item is null || !item.Enabled || item.Name != expected.Name || item.DataType != expected.DataType ||
                !string.IsNullOrEmpty(item.Expression))
                return false;
        }
        return true;
    }
}
