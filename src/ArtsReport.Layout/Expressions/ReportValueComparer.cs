using System.Globalization;

namespace ArtsReport.Layout;

/// <summary>集中比较数据带和交叉表排序值；数据带保留数字文本转换，维度排序保留原始类型。</summary>
internal sealed class ReportValueComparer(bool typedDimensions = false, Comparison<string>? textComparison = null) : IComparer<object?>
{
    /// <summary>数据带既有比较策略，数字文本按数字比较。</summary>
    public static ReportValueComparer Instance { get; } = new();
    /// <summary>交叉表维度策略，数值、日期、布尔、文本依次排序，同类型文本保留文化比较。</summary>
    public static ReportValueComparer Dimensions { get; } = new(true);

    /// <summary>比较原始值；交叉表使用类型分类保证混合数值和文本比较的传递性。</summary>
    public int Compare(object? x, object? y)
    {
        if (typedDimensions)
        {
            if (x is DBNull) x = null;
            if (y is DBNull) y = null;
        }
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;
        if (typedDimensions)
        {
            int category = Category(x).CompareTo(Category(y));
            if (category != 0) return category;
            if (Category(x) == 0)
                return TryDecimal(x, out decimal leftNumber) && TryDecimal(y, out decimal rightNumber)
                    ? leftNumber.CompareTo(rightNumber) : Convert.ToDouble(x, CultureInfo.InvariantCulture).CompareTo(Convert.ToDouble(y, CultureInfo.InvariantCulture));
            // 所有日期统一为时间点，不能在混合DateTime/Offset时交替使用本地钟面和UTC。
            if (Category(x) == 1) return UtcTicks(x).CompareTo(UtcTicks(y));
        }
        else if (TryDecimal(x, out decimal left) && TryDecimal(y, out decimal right)) return left.CompareTo(right);
        if (x is DateTime leftDate && y is DateTime rightDate) return leftDate.CompareTo(rightDate);
        if (x is bool leftBool && y is bool rightBool) return leftBool.CompareTo(rightBool);
        if (textComparison is not null && x is string a && y is string b) return textComparison(a, b);
        return (typedDimensions ? StringComparer.CurrentCulture : StringComparer.CurrentCultureIgnoreCase)
            .Compare(Convert.ToString(x, CultureInfo.CurrentCulture), Convert.ToString(y, CultureInfo.CurrentCulture));
    }

    private static int Category(object value) => value switch
    {
        byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal => 0,
        DateTime or DateTimeOffset => 1,
        bool => 2,
        _ => 3
    };
    private static long UtcTicks(object value) => value is DateTimeOffset offset ? offset.UtcTicks : ((DateTime)value).ToUniversalTime().Ticks;
    private static bool TryDecimal(object value, out decimal number) => decimal.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out number);
}
