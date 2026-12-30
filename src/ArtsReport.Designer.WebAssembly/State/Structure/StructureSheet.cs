using System.Collections;
using System.Globalization;
using System.Text.Json.Serialization.Metadata;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>交互式结构面板使用的导航栈。每个输入框只编辑当前节点的一项标量，子对象通过独立的新增、选择和删除按钮管理。</summary>
internal sealed class StructureSheet
{
    private static readonly Dictionary<Type, JsonPropertyInfo[]> Members = [];
    private static readonly Dictionary<Type, HashSet<string>> Optional = [];
    private readonly List<(string Caption, object Node)> _trail;
    internal DesignerEditSnapshot Start { get; }
    internal ReportDocument Document { get; }
    internal object Current => _trail[^1].Node;
    internal int Depth => _trail.Count;
    internal IEnumerable<string> Path => _trail.Select(item => item.Caption);
    internal IReadOnlyList<JsonPropertyInfo> Properties => Describe(Current.GetType());
    internal static IReadOnlyList<JsonDerivedType> Components => ReportJsonSerializerContext.Default.ReportComponent.PolymorphismOptions!.DerivedTypes.ToArray();

    internal StructureSheet(DesignerEditSnapshot snapshot, ReportDocument document)
    {
        Start = snapshot;
        Document = document;
        _trail = [("报表", document)];
    }

    /// <summary>只展示模型生成器已登记的可读写成员，不允许根据输入构造运行时类型或更改内部标识。</summary>
    internal static JsonPropertyInfo[] Describe(Type type)
    {
        lock (Members)
        {
            if (Members.TryGetValue(type, out var known)) return known;
            var info = ReportJsonSerializerContext.Default.GetTypeInfo(type)
                ?? throw new InvalidOperationException("当前对象不支持结构编辑。");
            var properties = info.Properties.Where(p => p.Get != null && p.Set != null &&
                p.Name is not ("id" or "schemaVersion") && p.PropertyType != typeof(ReportDocument)).ToArray();
            // 以新建节点的初值判定可移除项，不允许用户把必填字符串和页面设置改为 null。
            var defaults = info.CreateObject?.Invoke();
            Optional[type] = properties.Where(p => defaults != null && p.Get!(defaults) == null)
                .Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
            return Members[type] = properties;
        }
    }

    internal bool CanUnset(JsonPropertyInfo property)
    {
        lock (Members)
            return Optional.TryGetValue(Current.GetType(), out var names) && names.Contains(property.Name);
    }

    internal static Type ValueType(Type type) => Nullable.GetUnderlyingType(type) ?? type;
    internal static bool IsScalar(Type type) => type == typeof(string) || type.IsValueType;
    internal static bool IsList(Type type) => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>);
    internal static string Display(object? value) => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";

    /// <summary>从当前属性框读取单个用户输入。禁止把对象、数组和字典当作普通文本导入。</summary>
    internal static object? ReadValue(string input, Type target)
    {
        if (target == typeof(string)) return input;
        Type type = ValueType(target);
        if (input.Length == 0 && type != target) return null;
        if (type.IsEnum && Enum.TryParse(type, input, true, out var option) && option is not null &&
            (Enum.IsDefined(type, option) || input.Contains(',') && type.IsDefined(typeof(FlagsAttribute), false)) &&
            string.Equals(option.ToString(), input, StringComparison.OrdinalIgnoreCase)) return option;
        if (!type.IsPrimitive && type != typeof(decimal)) throw new FormatException("请从可用选项中选择。");
        object value = Convert.ChangeType(input, type, CultureInfo.InvariantCulture);
        if (value is double number && !double.IsFinite(number) || value is float single && !float.IsFinite(single))
            throw new FormatException("请填写有限数值。");
        return value;
    }

    internal void Back(int index)
    {
        if (index >= 0 && index < _trail.Count - 1)
            _trail.RemoveRange(index + 1, _trail.Count - index - 1);
    }

    internal void Open(string caption, object item)
    {
        if (_trail.Count >= 24) throw new InvalidOperationException("结构层级过深。");
        _trail.Add((caption, item));
    }

    /// <summary>利用内置模型的生成工厂建立空子项。组件类型只能来自工具栏支持的类型清单。</summary>
    internal void Add(JsonPropertyInfo member, Type? component = null)
    {
        Type type = member.PropertyType;
        if (IsList(type))
        {
            Type element = type.GetGenericArguments()[0];
            if (component is not null)
            {
                if (element != typeof(ReportComponent) || !Components.Any(c => c.DerivedType == component))
                    throw new InvalidOperationException("当前列表无法插入此组件。");
                element = component;
            }
            IList list = (IList?)member.Get!(Current) ?? (IList)Create(type);
            if (list.Count >= 10000) throw new InvalidOperationException("当前列表已达到编辑上限。");
            object item = Create(element);
            list.Add(item);
            if (member.Get!(Current) is null) member.Set!(Current, list);
            if (!IsScalar(element)) Open(StructureLabels.Name(member.Name) + " " + list.Count, item);
            return;
        }
        if (IsScalar(type) || member.Get!(Current) is not null) return;
        object child = Create(type);
        member.Set!(Current, child);
        if (child is not IDictionary) Open(StructureLabels.Name(member.Name), child);
    }

    private static object Create(Type type)
    {
        if (type == typeof(string)) return "";
        if (type == typeof(double)) return 0d;
        return ReportJsonSerializerContext.Default.GetTypeInfo(type)?.CreateObject?.Invoke()
            ?? throw new InvalidOperationException("此项请在专用属性面板创建。");
    }
}
