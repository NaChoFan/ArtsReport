using System.Text.Json;
using System.Text.Json.Serialization;

namespace ArtsReport.Server;

/// <summary>读取命名行集，避免反序列化成字典时后一个同名数据源静默覆盖前一个。</summary>
public sealed class ReportRowSetsJsonConverter : JsonConverter<Dictionary<string, JsonElement>>
{
    /// <summary>逐个读取数据源，按报表内核的名称规则拒绝重名。行字段与模板匹配由渲染服务统一校验。</summary>
    /// <param name="reader">位于行集对象起始处的读取器。</param>
    /// <param name="typeToConvert">命名行集字典类型。</param>
    /// <param name="options">宿主 JSON 选项；源名称不受属性命名策略影响。</param>
    /// <returns>包含独立 JSON 值，忽略名称大小写的行集字典。</returns>
    /// <exception cref="JsonException">输入不是对象、缺少值或名称重复。</exception>
    public override Dictionary<string, JsonElement> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException("dataSources 应为按名称组织的对象。");
        var result = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject) return result;
            if (reader.TokenType != JsonTokenType.PropertyName) throw new JsonException("缺少数据源名称。");
            string name = reader.GetString()!;
            if (string.IsNullOrWhiteSpace(name) || result.ContainsKey(name)) throw new JsonException("数据源名称为空或重复。");
            if (!reader.Read()) throw new JsonException("缺少数据源行集。");
            result.Add(name, JsonElement.ParseValue(ref reader));
        }
        throw new JsonException("数据源对象不完整。");
    }

    /// <summary>保留内部源名和数组结构，写出可供服务端直接使用的行集对象。</summary>
    /// <param name="writer">当前响应写入器。</param>
    /// <param name="value">来源名称与行集映射。</param>
    /// <param name="options">宿主 JSON 选项；业务字段名保持不变。</param>
    public override void Write(Utf8JsonWriter writer, Dictionary<string, JsonElement> value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (var (name, rows) in value)
        {
            writer.WritePropertyName(name);
            rows.WriteTo(writer);
        }
        writer.WriteEndObject();
    }
}
