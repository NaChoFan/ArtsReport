using System.Globalization;

namespace Demo.Examples.Catalog;

/// <summary>
/// 提供从参数字典安全解析强类型参数的静态辅助方法，解析失败时抛出清晰的中文参数异常。
/// </summary>
public static class ExampleParameterReader
{
    /// <summary>
    /// 读取字符串参数；未提供时回退到默认值。
    /// </summary>
    /// <param name="arguments">调用方传入的参数字典。</param>
    /// <param name="name">参数名称。</param>
    /// <param name="defaultValue">缺省时使用的默认值。</param>
    /// <param name="allowEmpty">是否允许空字符串；为 <see langword="false"/> 时空值将抛出异常。</param>
    /// <returns>解析后的字符串值。</returns>
    public static string GetString(
        IReadOnlyDictionary<string, string> arguments,
        string name,
        string defaultValue,
        bool allowEmpty = false)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        string raw = arguments.TryGetValue(name, out string? value) ? value : defaultValue;

        if (!allowEmpty && string.IsNullOrWhiteSpace(raw))
        {
            throw new ArgumentException($"参数“{name}”不能为空。", name);
        }

        return raw;
    }

    /// <summary>
    /// 读取整数参数，并校验其落在允许的上下界范围内。
    /// </summary>
    /// <param name="arguments">调用方传入的参数字典。</param>
    /// <param name="name">参数名称。</param>
    /// <param name="defaultValue">缺省时使用的默认值。</param>
    /// <param name="minValue">允许的最小值（含）。</param>
    /// <param name="maxValue">允许的最大值（含）。</param>
    /// <returns>通过范围校验的整数值。</returns>
    public static int GetInt(
        IReadOnlyDictionary<string, string> arguments,
        string name,
        int defaultValue,
        int minValue = int.MinValue,
        int maxValue = int.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (!arguments.TryGetValue(name, out string? raw) || string.IsNullOrWhiteSpace(raw))
        {
            return defaultValue;
        }

        if (!int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
        {
            throw new ArgumentException($"参数“{name}”必须是有效的整数，当前值：“{raw}”。", name);
        }

        if (parsed < minValue || parsed > maxValue)
        {
            throw new ArgumentOutOfRangeException(name, parsed, $"参数“{name}”必须在 {minValue} 到 {maxValue} 之间。");
        }

        return parsed;
    }

    /// <summary>
    /// 读取小数参数，并校验其落在允许的上下界范围内。
    /// </summary>
    /// <param name="arguments">调用方传入的参数字典。</param>
    /// <param name="name">参数名称。</param>
    /// <param name="defaultValue">缺省时使用的默认值。</param>
    /// <param name="minValue">允许的最小值（含）。</param>
    /// <param name="maxValue">允许的最大值（含）。</param>
    /// <returns>通过范围校验的小数值。</returns>
    public static decimal GetDecimal(
        IReadOnlyDictionary<string, string> arguments,
        string name,
        decimal defaultValue,
        decimal minValue = decimal.MinValue,
        decimal maxValue = decimal.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (!arguments.TryGetValue(name, out string? raw) || string.IsNullOrWhiteSpace(raw))
        {
            return defaultValue;
        }

        if (!decimal.TryParse(raw.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal parsed))
        {
            throw new ArgumentException($"参数“{name}”必须是有效的数字，当前值：“{raw}”。", name);
        }

        if (parsed < minValue || parsed > maxValue)
        {
            throw new ArgumentOutOfRangeException(name, parsed, $"参数“{name}”必须在 {minValue} 到 {maxValue} 之间。");
        }

        return parsed;
    }

    /// <summary>
    /// 读取双精度浮点参数，并校验为有限数值且满足上下界。
    /// </summary>
    /// <param name="arguments">调用方传入的参数字典。</param>
    /// <param name="name">参数名称。</param>
    /// <param name="defaultValue">缺省时使用的默认值。</param>
    /// <param name="minValue">允许的最小值（含）。</param>
    /// <param name="maxValue">允许的最大值（含）。</param>
    /// <returns>通过范围校验的双精度数值。</returns>
    public static double GetDouble(
        IReadOnlyDictionary<string, string> arguments,
        string name,
        double defaultValue,
        double minValue = double.MinValue,
        double maxValue = double.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (!arguments.TryGetValue(name, out string? raw) || string.IsNullOrWhiteSpace(raw))
        {
            return defaultValue;
        }

        if (!double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) || !double.IsFinite(parsed))
        {
            throw new ArgumentException($"参数“{name}”必须是有效的有限小数，当前值：“{raw}”。", name);
        }

        if (parsed < minValue || parsed > maxValue)
        {
            throw new ArgumentOutOfRangeException(name, parsed, $"参数“{name}”必须在 {minValue} 到 {maxValue} 之间。");
        }

        return parsed;
    }

    /// <summary>
    /// 读取布尔开关参数，支持 <c>true/false</c>、<c>1/0</c>、<c>是/否</c>。
    /// </summary>
    /// <param name="arguments">调用方传入的参数字典。</param>
    /// <param name="name">参数名称。</param>
    /// <param name="defaultValue">缺省时使用的默认值。</param>
    /// <returns>解析后的布尔值。</returns>
    public static bool GetBool(
        IReadOnlyDictionary<string, string> arguments,
        string name,
        bool defaultValue)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (!arguments.TryGetValue(name, out string? raw) || string.IsNullOrWhiteSpace(raw))
        {
            return defaultValue;
        }

        string normalized = raw.Trim();
        if (bool.TryParse(normalized, out bool parsed))
        {
            return parsed;
        }

        if (normalized is "1" or "是" or "yes" or "YES")
        {
            return true;
        }

        if (normalized is "0" or "否" or "no" or "NO")
        {
            return false;
        }

        throw new ArgumentException($"参数“{name}”必须是布尔值（true/false），当前值：“{raw}”。", name);
    }

    /// <summary>
    /// 读取枚举类型参数（忽略大小写）。
    /// </summary>
    /// <typeparam name="TEnum">目标枚举类型。</typeparam>
    /// <param name="arguments">调用方传入的参数字典。</param>
    /// <param name="name">参数名称。</param>
    /// <param name="defaultValue">缺省时使用的默认值。</param>
    /// <returns>解析后的枚举值。</returns>
    public static TEnum GetEnum<TEnum>(
        IReadOnlyDictionary<string, string> arguments,
        string name,
        TEnum defaultValue)
        where TEnum : struct, Enum
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (!arguments.TryGetValue(name, out string? raw) || string.IsNullOrWhiteSpace(raw))
        {
            return defaultValue;
        }

        if (!Enum.TryParse<TEnum>(raw.Trim(), ignoreCase: true, out TEnum parsed) || !Enum.IsDefined(parsed))
        {
            throw new ArgumentException($"参数“{name}”的取值“{raw}”不受支持。", name);
        }

        return parsed;
    }
}
