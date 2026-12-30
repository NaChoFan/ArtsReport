using System.Text.Json;
using ArtsReport.Core;

namespace ArtsReport.Data;

public sealed partial class JsonDataSourceResolver
{
    /// <summary>从宿主主动提供的 JSON 正文提取平面标量列。全表核对相同名称的类型，跳过嵌套对象与数组。</summary>
    /// <param name="name">数据源名，仅用于给出可定位的诊断。</param>
    /// <param name="json">对象或对象数组正文，不接受文件地址。</param>
    /// <param name="query">当前 JSON 源的取数路径，其他类型的查询不可传入。</param>
    /// <returns>按列首次出现的顺序返回字段，混合类型回到普通标量读取语义。</returns>
    internal static IReadOnlyList<ReportDataField> DiscoverFields(string name, string json, string? query = null)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            ValidateUniqueProperties(document.RootElement, "$", name, default);
            var selected = SelectElement(document.RootElement, query);
            IEnumerable<JsonElement> rows = selected.ValueKind == JsonValueKind.Array ? selected.EnumerateArray() : [selected];
            Dictionary<string, string?> types = new(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
            {
                if (row.ValueKind != JsonValueKind.Object)
                    throw new ReportDataSourceException($"数据源 {name} 需要 JSON 对象或对象数组。");
                foreach (var column in row.EnumerateObject())
                {
                    string? current = column.Value.ValueKind switch
                    {
                        JsonValueKind.Number when column.Value.TryGetDecimal(out _) => "Decimal",
                        JsonValueKind.True or JsonValueKind.False => "Boolean",
                        JsonValueKind.Null => null,
                        JsonValueKind.Object or JsonValueKind.Array => "",
                        _ => "String",
                    };
                    types.TryGetValue(column.Name, out var previous);
                    types[column.Name] = (previous, current) switch
                    {
                        ("", _) or (_, "") => "",
                        (null, _) => current,
                        (_, null) => previous,
                        _ => previous == current ? previous : "String",
                    };
                }
            }
            return types.Where(pair => pair.Value != "").Select(pair =>
                new ReportDataField { Name = pair.Key, DataType = pair.Value ?? "String" }).ToArray();
        }
        catch (JsonException)
        {
            throw new ReportDataSourceException($"数据源 {name} 的 JSON 正文无效。");
        }
    }
}
