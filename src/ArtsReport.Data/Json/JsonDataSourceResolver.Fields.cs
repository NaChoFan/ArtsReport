using System.Text.Json;
using ArtsReport.Core;

namespace ArtsReport.Data;

public sealed partial class JsonDataSourceResolver
{
    /// <summary>每次解析独立编译字段路径，不按每行重新拆分，不写模板或全局缓存。</summary>
    private static ReportFieldBindings CreateFieldBindings(ReportDataSource source, CancellationToken token)
        => ReportFieldBindings.Create(source, token);

    /// <summary>完整扁平键优先以兼容已有调用方，其次逐层读取对象；缺失/null为空，数组/标量中间节点拒绝。</summary>
    private static JsonElement ResolveFieldPath(JsonElement root, ReportPathBinding binding, string sourceName)
    {
        if (root.ValueKind == JsonValueKind.Object && TryFindProperty(root, binding.Path, out JsonElement flat)) return flat;
        JsonElement current = root;
        foreach (string segment in binding.Segments)
        {
            if (current.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return default;
            if (current.ValueKind != JsonValueKind.Object)
                throw new ReportDataSourceException($"数据源 {sourceName} 的字段 {binding.Field.Name} 路径 {binding.Path} 的中间节点不是JSON对象。");
            if (!TryFindProperty(current, segment, out current)) return default;
        }
        return current;
    }

    /// <summary>字段路径沿用报表字段大小写无关约定，不改变数据源Query原有的匹配规则。</summary>
    private static bool TryFindProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.TryGetProperty(name, out value)) return true;
        foreach (JsonProperty property in element.EnumerateObject())
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        return false;
    }

}
