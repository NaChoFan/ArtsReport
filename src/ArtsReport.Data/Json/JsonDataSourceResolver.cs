using System.Text.Json;
using ArtsReport.Core;

namespace ArtsReport.Data;

/// <summary>
/// 提供 JSON 数据源解析能力。
/// </summary>
public sealed partial class JsonDataSourceResolver : IReportDataSourceResolver
{
    /// <inheritdoc />
    public bool CanResolve(ReportDataSource dataSource)
    {
        return dataSource.Kind == ReportDataSourceKind.Json;
    }

    /// <inheritdoc />
    public async Task<ReportDataTable> ResolveAsync(ReportDataSource dataSource, ReportDataResolveOptions options, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // 业务入口的JSON正文与模板文件源必须在探测文件之前分开；失败时不能回退读本机文件。
        string json = options.InlineJsonSources.TryGetValue(dataSource.Name, out string? inline)
            ? inline ?? throw new ReportDataSourceException($"数据源 {dataSource.Name} 的运行时JSON正文不能为null。")
            : await ReadJsonAsync(dataSource, cancellationToken).ConfigureAwait(false);

        return ResolveJsonContent(dataSource, json, dataSource.Query, cancellationToken);
    }

    /// <summary>
    /// 将 JSON 正文按指定查询路径和字段声明解析为运行时数据表，供 JSON 与 REST 解析器复用。
    /// </summary>
    internal ReportDataTable ResolveJsonContent(ReportDataSource dataSource, string json, string? queryPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            ValidateUniqueProperties(document.RootElement, "$", dataSource.Name, cancellationToken);
            JsonElement selectedElement = SelectElement(document.RootElement, queryPath);
            ReportFieldBindings fieldTypes = CreateFieldBindings(dataSource, cancellationToken);
            List<ReportDataRow> rows = CreateRows(selectedElement, dataSource.Name, fieldTypes, cancellationToken);

            return new ReportDataTable(dataSource.Name, rows);
        }
        catch (JsonException exception)
        {
            throw new ReportDataSourceException($"数据源 {dataSource.Name} 的 JSON 内容无效。", exception);
        }
    }

    private static async Task<string> ReadJsonAsync(ReportDataSource dataSource, CancellationToken cancellationToken)
    {
        // 数组和对象正文直接用于解析，不能将模板中的正文当作本机路径探测。
        if (ReportDataSource.StartsWithJsonContainer(dataSource.Source)) return dataSource.Source;
        if (File.Exists(dataSource.Source))
        {
            return await File.ReadAllTextAsync(dataSource.Source, cancellationToken).ConfigureAwait(false);
        }

        return dataSource.Source;
    }

    private static JsonElement SelectElement(JsonElement root, string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return root;
        }

        JsonElement current = root;

        foreach (string segment in query.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(segment, out current))
            {
                throw new ReportDataSourceException($"JSON 数据源查询路径 {query} 无效，找不到节点 {segment}。");
            }
        }

        return current;
    }

    private static List<ReportDataRow> CreateRows(JsonElement element, string sourceName, ReportFieldBindings fieldTypes, CancellationToken token)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            List<ReportDataRow> rows = [];
            foreach (JsonElement item in element.EnumerateArray())
                rows.Add(CreateRow(item, sourceName, fieldTypes, token));
            return rows;
        }

        return [CreateRow(element, sourceName, fieldTypes, token)];
    }

    private static ReportDataRow CreateRow(JsonElement element, string sourceName, ReportFieldBindings fieldTypes, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Dictionary<string, object?> values = new(StringComparer.OrdinalIgnoreCase);
        if (element.ValueKind != JsonValueKind.Object)
        {
            values["Value"] = ReadField(element, "Value", sourceName, fieldTypes.Direct);
        }
        else
        {
            foreach (JsonProperty property in element.EnumerateObject())
            {
                token.ThrowIfCancellationRequested();
                values.Add(property.Name, ReadField(property.Value, property.Name, sourceName, fieldTypes.Direct));
            }
        }

        foreach (ReportPathBinding binding in fieldTypes.Paths)
        {
            token.ThrowIfCancellationRequested();
            JsonElement selected = ResolveFieldPath(element, binding, sourceName);
            object? value = ReadDeclaredValue(selected, binding.Field, sourceName);
            values[binding.Path] = value;
            if (binding.BindAlias) values[binding.Field.Name] = value;
        }

        return new ReportDataRow(values);
    }

    /// <summary>只对支持的显式标量声明执行严格转换；错误不附带可能包含敏感业务数据的JSON原文。</summary>
    private static object? ReadField(JsonElement element, string fieldName, string sourceName, IReadOnlyDictionary<string, ReportDataField> fieldTypes)
    {
        if (!fieldTypes.TryGetValue(fieldName, out ReportDataField? field)) return ConvertValue(element);
        return ReadDeclaredValue(element, field, sourceName);
    }

    /// <summary>直接字段与路径叶子使用相同类型入口，缺失路径规范为空而非默认业务值。</summary>
    private static object? ReadDeclaredValue(JsonElement element, ReportDataField field, string sourceName)
    {
        if (element.ValueKind == JsonValueKind.Undefined) return null;
        try
        {
            return JsonSchemaValueReader.TryRead(element, field.DataType, out object? value) ? value : ConvertValue(element);
        }
        catch (FormatException exception)
        {
            string path = !string.IsNullOrWhiteSpace(field.Path) && !string.Equals(field.Path, field.Name, StringComparison.OrdinalIgnoreCase)
                ? $"（路径 {field.Path}）" : string.Empty;
            throw new ReportDataSourceException($"数据源 {sourceName} 的字段 {field.Name}{path} 无法读取为声明的 {field.DataType} 类型。", exception);
        }
    }

    private static object? ConvertValue(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number when element.TryGetInt64(out long integer) => integer,
            JsonValueKind.Number when element.TryGetDouble(out double number) => number,
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null => null,
            _ => element.GetRawText(),
        };
    }
}
