using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Xml.Linq;
using ArtsReport.Core;

namespace ArtsReport.Mcp;

/// <summary>从产品模型元数据发现可编辑类型与属性，避免另行维护易漂移的组件属性清单。</summary>
internal static class TemplateModelCatalog
{
    private static readonly IReadOnlyDictionary<string, Type> Types = Discover();

    internal static object Describe(string? name, JsonNode? example)
    {
        if (string.IsNullOrWhiteSpace(name)) return new
        {
            types = Types.Values.OrderBy(type => type.Name).Select(type => new
            {
                name = type.Name, kind = type.IsEnum ? "enum" : "object", discriminator = Discriminator(type),
            }).ToArray(),
            instructions = "传入typeName查询属性和枚举；组件示例来自产品序列化器。JSON属性使用camelCase，坐标和尺寸单位毫米。enumNames对应字符串枚举名，enumValues为底层数值；写入方式以真实示例为准。",
        };
        Type type = Resolve(name);
        if (type.IsEnum) return new { typeName = type.Name, enumNames = Enum.GetNames(type), enumValues = Enum.GetValues(type).Cast<object>().Select(Convert.ToInt64).ToArray() };
        Dictionary<string, string> comments = ReadComments();
        return new
        {
            typeName = type.Name, discriminator = Discriminator(type), example,
            properties = Properties(type).Select(property => new
            {
                name = property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? JsonNamingPolicy.CamelCase.ConvertName(property.Name),
                typeName = FriendlyName(property.PropertyType), editable = property.SetMethod?.IsPublic == true,
                description = comments.GetValueOrDefault($"P:{property.DeclaringType!.FullName}.{property.Name}", ""),
            }).ToArray(),
        };
    }

    internal static Type Resolve(string name) => Types.TryGetValue(name, out Type? type)
        ? type : throw new ArgumentException("未知模板模型类型；请先省略typeName获取允许的类型清单。");

    private static Dictionary<string, Type> Discover()
    {
        Queue<Type> pending = new([typeof(ReportDocument)]);
        Dictionary<string, Type> result = new(StringComparer.Ordinal);
        while (pending.TryDequeue(out Type? candidate))
        {
            Type type = Nullable.GetUnderlyingType(candidate) ?? candidate;
            if (type.IsGenericType) { foreach (Type argument in type.GetGenericArguments()) pending.Enqueue(argument); continue; }
            if (type.Assembly != typeof(ReportDocument).Assembly || result.ContainsKey(type.Name)) continue;
            result.Add(type.Name, type);
            if (type.IsEnum) continue;
            foreach (PropertyInfo property in Properties(type)) pending.Enqueue(property.PropertyType);
            foreach (JsonDerivedTypeAttribute derived in type.GetCustomAttributes<JsonDerivedTypeAttribute>()) pending.Enqueue(derived.DerivedType);
        }
        return result;
    }

    private static IEnumerable<PropertyInfo> Properties(Type type) => type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
        .Where(property => property.GetMethod?.IsPublic == true && property.GetIndexParameters().Length == 0
            && property.GetCustomAttribute<JsonIgnoreAttribute>()?.Condition != JsonIgnoreCondition.Always);

    private static string FriendlyName(Type type)
    {
        if (Nullable.GetUnderlyingType(type) is Type underlying) return FriendlyName(underlying) + "?";
        if (type.IsGenericType) return type.Name.Split('`')[0] + "<" + string.Join(",", type.GetGenericArguments().Select(FriendlyName)) + ">";
        return type.Name;
    }

    private static string? Discriminator(Type type) => typeof(ReportComponent).GetCustomAttributes<JsonDerivedTypeAttribute>()
        .FirstOrDefault(attribute => attribute.DerivedType == type)?.TypeDiscriminator?.ToString();

    private static Dictionary<string, string> ReadComments()
    {
        string path = Path.ChangeExtension(typeof(ReportDocument).Assembly.Location, ".xml");
        if (!File.Exists(path)) return [];
        return XDocument.Load(path).Descendants("member").Where(member => member.Attribute("name") is not null)
            .ToDictionary(member => (string)member.Attribute("name")!, member => string.Join(" ", (member.Element("summary")?.Value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
    }
}
