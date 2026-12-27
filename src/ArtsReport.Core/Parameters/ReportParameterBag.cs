namespace ArtsReport.Core;

/// <summary>
/// 表示运行时报表参数集合。
/// </summary>
public sealed class ReportParameterBag
{
    private readonly Dictionary<string, object?> _values = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 获取参数名称集合。
    /// </summary>
    public IReadOnlyCollection<string> Names => _values.Keys;

    /// <summary>
    /// 获取参数数量。
    /// </summary>
    public int Count => _values.Count;

    /// <summary>
    /// 设置参数值。
    /// </summary>
    /// <param name="name">参数名称。</param>
    /// <param name="value">参数值。</param>
    public void Set(string name, object? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _values[name] = value;
    }

    /// <summary>
    /// 尝试获取参数值。
    /// </summary>
    /// <param name="name">参数名称。</param>
    /// <param name="value">参数值。</param>
    /// <returns>找到参数时返回 true；否则返回 false。</returns>
    public bool TryGet(string name, out object? value)
    {
        return _values.TryGetValue(name, out value);
    }

    /// <summary>
    /// 获取参数值。参数不存在时返回空。
    /// </summary>
    /// <param name="name">参数名称。</param>
    /// <returns>参数值；参数不存在时返回空。</returns>
    public object? Get(string name)
    {
        return TryGet(name, out object? value) ? value : null;
    }

    /// <summary>
    /// 使用报表参数定义创建参数集合；默认值按声明类型解析，非法值明确失败。
    /// </summary>
    /// <param name="parameters">参数定义集合。</param>
    /// <returns>参数集合。</returns>
    /// <exception cref="FormatException">默认值不符合声明类型或固定格式；不会返回部分参数袋。</exception>
    public static ReportParameterBag FromDefinitions(IEnumerable<ReportParameter> parameters)
    {
        ReportParameterBag bag = new();

        foreach (var entry in ReportParameterTree.Enumerate(parameters))
        {
            bag.Set(entry.FullName, ReportParameterDefaultValue.Parse(entry.Parameter));
        }

        return bag;
    }
}
