using System.Data;
using System.Data.Common;
using System.Globalization;
using ArtsReport.Core;

namespace ArtsReport.Data;

/// <summary>把模板查询参数绑定为独立 DbParameter，绝不把值拼接到 SQL 文本。</summary>
internal static class SqlParameterBinder
{
    internal static void Bind(DbCommand command, ReportDataSource source, ReportDataResolveOptions options)
    {
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        foreach (ReportDataParameter definition in source.Parameters)
        {
            if (string.IsNullOrWhiteSpace(definition.Name) || !names.Add(definition.Name))
                throw new ReportDataSourceException($"数据源 {source.Name} 存在空名或重复查询参数。");
            if (!Enum.IsDefined(definition.Direction)) throw new ReportDataSourceException($"查询参数 {definition.Name} 的方向无效。");
            object? value = definition.Direction is ParameterDirection.Input or ParameterDirection.InputOutput
                ? ResolveValue(definition, options) : null;
            DbParameter parameter = command.CreateParameter();
            parameter.ParameterName = definition.Name;
            if (definition.Size < -1) throw new ReportDataSourceException($"查询参数 {definition.Name} 的长度无效。");
            string type = definition.DataType.Trim();
            if (type.StartsWith("System.", StringComparison.Ordinal)) type = type[7..];
            try
            {
                parameter.Direction = definition.Direction;
                if (definition.Size != 0) parameter.Size = definition.Size;
                (parameter.DbType, Type target) = int.TryParse(type, out int providerType)
                    ? SqlProviderParameterTypes.Resolve(options.ConnectionProvider, providerType)
                    : type.ToLowerInvariant() switch
                {
                    "string" => (DbType.String, typeof(string)),
                    "boolean" or "bool" => (DbType.Boolean, typeof(bool)),
                    "byte" => (DbType.Byte, typeof(byte)),
                    "int16" or "short" => (DbType.Int16, typeof(short)),
                    "int32" or "int" => (DbType.Int32, typeof(int)),
                    "int64" or "long" => (DbType.Int64, typeof(long)),
                    "decimal" => (DbType.Decimal, typeof(decimal)),
                    "double" => (DbType.Double, typeof(double)),
                    "single" or "float" => (DbType.Single, typeof(float)),
                    "datetime" => (DbType.DateTime, typeof(DateTime)),
                    "guid" => (DbType.Guid, typeof(Guid)),
                    "byte[]" => (DbType.Binary, typeof(byte[])),
                    _ => throw new ReportDataSourceException($"查询参数 {definition.Name} 的类型 {definition.DataType} 尚未支持。"),
                };
                parameter.Value = value is null or DBNull ? DBNull.Value
                    : target.IsInstanceOfType(value) ? value
                    : target == typeof(Guid) ? Guid.Parse(Convert.ToString(value, CultureInfo.InvariantCulture)!)
                    : target == typeof(byte[]) ? Convert.FromBase64String(Convert.ToString(value, CultureInfo.InvariantCulture)!)
                    : target == typeof(DateTimeOffset) ? DateTimeOffset.Parse(Convert.ToString(value, CultureInfo.InvariantCulture)!, CultureInfo.InvariantCulture)
                    : target == typeof(TimeSpan) ? TimeSpan.Parse(Convert.ToString(value, CultureInfo.InvariantCulture)!, CultureInfo.InvariantCulture)
                    : Convert.ChangeType(value, target, CultureInfo.InvariantCulture);
                // 在类型和值之后应用元数据，兼容会在赋值时推断精度的驱动；空值与输出参数同样需要该元数据。
                if (definition.Precision is byte precision) parameter.Precision = precision;
                if (definition.Scale is byte scale) parameter.Scale = scale;
            }
            catch (Exception error) when (error is FormatException or OverflowException or InvalidCastException)
            {
                // 不把参数值拼到异常中，避免凭据、身份证号等敏感输入进入服务日志。
                throw new ReportDataSourceException($"查询参数 {definition.Name} 无法转换为声明类型 {definition.DataType}。");
            }
            catch (Exception error) when (error is ArgumentException or NotSupportedException)
            {
                // SQLite等Provider可能拒绝输出方向、长度或精度。统一中文诊断，不回退类型，也不拼接可能含值的驱动错误。
                throw new ReportDataSourceException($"查询参数 {definition.Name} 的配置不被当前数据库驱动支持，请检查方向、类型、长度及精度。");
            }
            command.Parameters.Add(parameter);
        }
    }

    private static object? ResolveValue(ReportDataParameter definition, ReportDataResolveOptions options)
    {
        if (string.IsNullOrWhiteSpace(definition.Expression)) return definition.DefaultValue;
        string expression = definition.Expression.Trim();
        if (options.EvaluateParameterExpression is not null) return options.EvaluateParameterExpression(expression, options.Parameters);
        bool bracketed = expression.StartsWith('[') && expression.EndsWith(']');
        if (bracketed) expression = expression[1..^1];
        const string prefix = "Parameters.";
        // 商业 FRX 使用 [参数名]，统一模型使用 [Parameters.参数名]；这里只查参数袋，绝不求值任意代码。
        if (bracketed && !expression.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && options.Parameters.TryGet(expression, out object? direct))
            return direct;
        if (!expression.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || expression.Contains('[') || expression.Contains(']'))
            throw new ReportDataSourceException($"查询参数 {definition.Name} 的表达式需要宿主提供求值器。");
        if (!options.Parameters.TryGet(expression[prefix.Length..], out object? value))
            throw new ReportDataSourceException($"查询参数 {definition.Name} 引用了不存在的报表参数。");
        return value;
    }
}
