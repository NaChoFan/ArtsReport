using System.Data;

namespace ArtsReport.Data;

/// <summary>按已核实的 Provider 定义解释原始整数编码，不把 SqlDbType 数字误当 DbType。</summary>
internal static class SqlProviderParameterTypes
{
    internal static (DbType DatabaseType, Type ValueType) Resolve(string? provider, int code)
    {
        // FastReport 官方 GetParameterType 文档明确 MsSqlDataConnection 使用 SqlDbType。
        // 仅映射能通过公共 DbType 无损表达的常见类型；专属类型交给后续 Provider 适配器。
        if (!string.Equals(provider, "MsSqlDataConnection", StringComparison.OrdinalIgnoreCase))
            throw new ReportDataSourceException($"连接 Provider {provider ?? "未指定"} 的整数参数类型 {code} 尚未配置映射。");
        return (SqlDbType)code switch
        {
            SqlDbType.BigInt => (DbType.Int64, typeof(long)),
            SqlDbType.Int => (DbType.Int32, typeof(int)),
            SqlDbType.SmallInt => (DbType.Int16, typeof(short)),
            SqlDbType.TinyInt => (DbType.Byte, typeof(byte)),
            SqlDbType.Bit => (DbType.Boolean, typeof(bool)),
            SqlDbType.Decimal => (DbType.Decimal, typeof(decimal)),
            SqlDbType.Float => (DbType.Double, typeof(double)),
            SqlDbType.Real => (DbType.Single, typeof(float)),
            SqlDbType.NVarChar => (DbType.String, typeof(string)),
            SqlDbType.VarChar => (DbType.AnsiString, typeof(string)),
            SqlDbType.NChar => (DbType.StringFixedLength, typeof(string)),
            SqlDbType.Char => (DbType.AnsiStringFixedLength, typeof(string)),
            SqlDbType.VarBinary => (DbType.Binary, typeof(byte[])),
            SqlDbType.UniqueIdentifier => (DbType.Guid, typeof(Guid)),
            SqlDbType.Date => (DbType.Date, typeof(DateTime)),
            SqlDbType.DateTime => (DbType.DateTime, typeof(DateTime)),
            SqlDbType.DateTime2 => (DbType.DateTime2, typeof(DateTime)),
            SqlDbType.DateTimeOffset => (DbType.DateTimeOffset, typeof(DateTimeOffset)),
            SqlDbType.Time => (DbType.Time, typeof(TimeSpan)),
            SqlDbType.Xml => (DbType.Xml, typeof(string)),
            _ => throw new ReportDataSourceException($"SQL Server 参数类型 {code} 需要专用 Provider 适配，不能安全降级。"),
        };
    }
}
