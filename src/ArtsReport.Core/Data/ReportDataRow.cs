namespace ArtsReport.Core;

/// <summary>
/// 表示运行时报表数据行。
/// </summary>
public sealed class ReportDataRow
{
    private readonly Dictionary<string, object?> _values;

    /// <summary>
    /// 初始化 <see cref="ReportDataRow"/> 类的新实例。
    /// </summary>
    public ReportDataRow()
        : this(new Dictionary<string, object?>())
    {
    }

    /// <summary>
    /// 初始化 <see cref="ReportDataRow"/> 类的新实例。
    /// </summary>
    /// <param name="values">字段值集合。</param>
    public ReportDataRow(IDictionary<string, object?> values)
    {
        _values = new Dictionary<string, object?>(values, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 获取字段名称集合。
    /// </summary>
    public IReadOnlyCollection<string> FieldNames => _values.Keys;

    /// <summary>
    /// 尝试获取字段值。
    /// </summary>
    /// <param name="fieldName">字段名称。</param>
    /// <param name="value">字段值。</param>
    /// <returns>找到字段时返回 true；否则返回 false。</returns>
    public bool TryGet(string fieldName, out object? value)
    {
        return _values.TryGetValue(fieldName, out value);
    }

    /// <summary>
    /// 获取字段值。字段不存在时返回空。
    /// </summary>
    /// <param name="fieldName">字段名称。</param>
    /// <returns>字段值；字段不存在时返回空。</returns>
    public object? Get(string fieldName)
    {
        return TryGet(fieldName, out object? value) ? value : null;
    }

    /// <summary>
    /// 设置字段值。计算字段处理器使用该方法把派生值写回当前数据行，供过滤、排序和组件共享。
    /// </summary>
    /// <param name="fieldName">字段名称。</param>
    /// <param name="value">字段值。</param>
    public void Set(string fieldName, object? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fieldName);
        _values[fieldName] = value;
    }
}
