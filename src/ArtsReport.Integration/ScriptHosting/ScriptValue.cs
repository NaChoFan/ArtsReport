using System.Globalization;
using ArtsReport.Core;
using ArtsReport.Scripting;

namespace ArtsReport.Integration.ScriptHosting;

/// <summary>脚本参数、字段和结果共用的值协议。仅允许静态登记的 CLR 类型，不根据消息中的类型名加载程序集。</summary>
internal sealed class ScriptValue
{
    private const int MaxDepth = 16;
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private static readonly Dictionary<Type, Func<object, int, ScriptValue>> Writers = [];
    private static readonly Dictionary<string, Func<ScriptValue, object?>> Readers = new(StringComparer.Ordinal);

    /// <summary>协议约定的标量或容器标识，区分同文本表示的不同 CLR 类型。</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>标量使用固定区域的往返文本，二进制值使用 Base64，空值和容器无此字段。</summary>
    public string? Text { get; set; }

    /// <summary>一维数组的有序元素，允许空数组和可空引用元素。</summary>
    public ScriptValue[]? Items { get; set; }

    /// <summary>字符串键字典的成员，保留显式空值和原始键名。</summary>
    public Dictionary<string, ScriptValue>? Members { get; set; }

    /// <summary>登记标量及相应的数组编码器。所有泛型实例均在编译时确定，禁止动态构造类型。</summary>
    static ScriptValue()
    {
        Register<string>("string", value => value, text => text);
        Register<bool>("bool", value => value.ToString(), bool.Parse);
        Register<char>("char", value => ((ushort)value).ToString(Invariant), text => (char)ushort.Parse(text, Invariant));
        RegisterNumber<byte>("byte");
        RegisterNumber<sbyte>("sbyte");
        RegisterNumber<short>("short");
        RegisterNumber<ushort>("ushort");
        RegisterNumber<int>("int");
        RegisterNumber<uint>("uint");
        RegisterNumber<long>("long");
        RegisterNumber<ulong>("ulong");
        RegisterNumber<float>("float");
        RegisterNumber<double>("double");
        RegisterNumber<decimal>("decimal");
        Register<Guid>("guid", value => value.ToString("D"), text => Guid.ParseExact(text, "D"));
        Register<DateTime>("datetime", value => value.ToString("O", Invariant),
            text => DateTime.ParseExact(text, "O", Invariant, DateTimeStyles.RoundtripKind));
        Register<DateTimeOffset>("offset", value => value.ToString("O", Invariant), text => DateTimeOffset.ParseExact(text, "O", Invariant));
        Register<DateOnly>("date", value => value.ToString("O", Invariant), text => DateOnly.ParseExact(text, "O", Invariant));
        Register<TimeOnly>("time", value => value.ToString("O", Invariant), text => TimeOnly.ParseExact(text, "O", Invariant));
        Register<TimeSpan>("span", value => value.ToString("c", Invariant), text => TimeSpan.ParseExact(text, "c", Invariant));
        Register<byte[]>("binary", Convert.ToBase64String, Convert.FromBase64String);
        RegisterArray<object?>("object[]");
    }

    /// <summary>按原数值类型编解码，避免 JSON 数字反序列化造成整数宽度变化和金额精度损失。</summary>
    /// <typeparam name="T">明确支持的数值类型。</typeparam>
    /// <param name="kind">唯一的协议标识。</param>
    private static void RegisterNumber<T>(string kind) where T : struct, IFormattable, IParsable<T>
        => Register<T>(kind, value => value.ToString(null, Invariant), text => T.Parse(text, Invariant));

    /// <summary>为一个已知标量建立双向映射。字节数组整体编码，避免为每个字节创建协议对象。</summary>
    /// <typeparam name="T">标量的精确 CLR 类型。</typeparam>
    /// <param name="kind">唯一的协议标识。</param>
    /// <param name="write">将非空值转换成可往返文本。</param>
    /// <param name="read">将文本还原为原类型。</param>
    private static void Register<T>(string kind, Func<T, string> write, Func<string, T> read)
    {
        Writers.Add(typeof(T), (value, _) => new() { Kind = kind, Text = write((T)value) });
        Readers.Add(kind, encoded => read(encoded.Text ?? throw new ReportScriptException("脚本标量缺少值。")));
        if (typeof(T) != typeof(byte)) RegisterArray<T>(kind + "[]");
    }

    /// <summary>为一维数组登记明确的元素类型，保证还原空数组后仍可按原类型传给脚本方法。</summary>
    /// <typeparam name="T">数组元素的已知类型。</typeparam>
    /// <param name="kind">包含数组标记的协议名称。</param>
    private static void RegisterArray<T>(string kind)
    {
        Writers.Add(typeof(T[]), (value, depth) => new()
        {
            Kind = kind,
            Items = Array.ConvertAll((T[])value, item => Encode(item, depth + 1))
        });
        Readers.Add(kind, encoded => Array.ConvertAll(encoded.Items ?? throw new ReportScriptException("脚本数组缺少元素集合。"),
            item => (T)item.ToObject()!));
    }

    /// <summary>将宿主参数、字段或脚本结果复制成可由 JSON 源生成器读写的有类型值。</summary>
    /// <param name="value">待传输的 CLR 值，可为空或数据库空值。</param>
    /// <returns>独立于原业务对象的快照。</returns>
    /// <exception cref="ReportScriptException">遇到不支持的类型、循环引用或嵌套过深。</exception>
    internal static ScriptValue From(object? value) => Encode(value, 0);

    /// <summary>复制报表的全部有效参数，保留不区分大小写的查找规则。</summary>
    /// <param name="parameters">已合并模板默认值和本次覆盖的参数集合。</param>
    /// <returns>按实际参数路径索引的快照。</returns>
    internal static Dictionary<string, ScriptValue> FromParameters(ReportParameterBag parameters)
        => parameters.Names.ToDictionary(name => name, name => From(parameters.Get(name)), StringComparer.OrdinalIgnoreCase);

    /// <summary>递归复制有限深度的值。未知业务类型必须由调用方先投影为协议支持的值。</summary>
    /// <param name="value">当前值或容器。</param>
    /// <param name="depth">从根开始累计的嵌套层数，用于阻止循环容器耗尽调用栈。</param>
    /// <returns>当前值的协议表示。</returns>
    private static ScriptValue Encode(object? value, int depth)
    {
        if (depth > MaxDepth) throw new ReportScriptException($"脚本值存在循环引用或嵌套超过 {MaxDepth} 层。");
        if (value is null) return new() { Kind = "null" };
        if (value is DBNull) return new() { Kind = "dbnull" };
        if (Writers.TryGetValue(value.GetType(), out var write)) return write(value, depth);
        if (value is IReadOnlyDictionary<string, object?> dictionary)
        {
            bool ignoreCase = dictionary is Dictionary<string, object?> map && map.Comparer.Equals(StringComparer.OrdinalIgnoreCase);
            return new()
            {
                Kind = ignoreCase ? "map-ignore-case" : "map",
                Members = dictionary.ToDictionary(pair => pair.Key, pair => Encode(pair.Value, depth + 1), StringComparer.Ordinal)
            };
        }
        throw new ReportScriptException($"独立脚本进程不支持值类型 {value.GetType().FullName}，请先投影为标量、数组或字符串键字典。");
    }

    /// <summary>按协议标识恢复强类型值，既不推测数字类型，也不把未知标识降级为字符串。</summary>
    /// <returns>脚本和报表可读取的 CLR 值。</returns>
    /// <exception cref="ReportScriptException">协议类型未知或所需载荷缺失。</exception>
    internal object? ToObject() => Kind switch
    {
        "null" => null,
        "dbnull" => DBNull.Value,
        "map" or "map-ignore-case" when Members is not null => Members.ToDictionary(pair => pair.Key, pair => pair.Value.ToObject(),
            Kind == "map" ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase),
        _ when Readers.TryGetValue(Kind, out var read) => read(this),
        _ => throw new ReportScriptException("无法还原脚本值，协议类型未知或值不完整。")
    };

    /// <summary>按类型和内容比较两个参数快照，防止跨进程重建的数组和字典被误判成运行时覆盖。</summary>
    /// <param name="other">同一参数的另一次快照。</param>
    /// <returns>标量内容、数组顺序或字典键值均相同则返回真。</returns>
    internal bool SameValue(ScriptValue other)
    {
        if (Kind != other.Kind || Text != other.Text) return false;
        if (Items is not null)
            return other.Items is { } items && items.Length == Items.Length && Items.Zip(items).All(pair => pair.First.SameValue(pair.Second));
        if (Members is not null)
            return other.Members is { } members && members.Count == Members.Count &&
                Members.All(pair => members.TryGetValue(pair.Key, out ScriptValue? item) && pair.Value.SameValue(item));
        return true;
    }
}
