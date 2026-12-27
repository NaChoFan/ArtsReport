using System.Text.Json;

namespace ArtsReport.Data;

public sealed partial class JsonDataSourceResolver
{
    /// <summary>
    /// 在Query选取和字段转换前拒绝歧义键；每个对象独立比较，不把不同业务行的同名字段视为重复。
    /// JSON DOM深度受默认解析上限约束，递归只保留当前层级状态，不把整批行压入额外工作栈。
    /// </summary>
    private static void ValidateUniqueProperties(JsonElement element, string path, string sourceName, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (element.ValueKind == JsonValueKind.Object)
        {
            HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
            foreach (JsonProperty property in element.EnumerateObject())
            {
                token.ThrowIfCancellationRequested();
                if (!names.Add(property.Name))
                    throw new ReportDataSourceException($"数据源 {sourceName} 的JSON对象 {path} 包含重复字段 {property.Name}（字段匹配忽略大小写）。");
                if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                    ValidateUniqueProperties(property.Value, path + "." + property.Name, sourceName, token);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            int index = 0;
            foreach (JsonElement item in element.EnumerateArray())
            {
                token.ThrowIfCancellationRequested();
                if (item.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                    ValidateUniqueProperties(item, $"{path}[{index}]", sourceName, token);
                index++;
            }
        }
    }
}
