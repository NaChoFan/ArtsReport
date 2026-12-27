namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>把带时间语义的数值从Excel编码转换为原生ODF日期或duration，避免依赖阅读器零日解释。</summary>
internal static class OdsNumericTemporalValueResolver
{
    /// <summary>转换本次写出值的独立副本；不改准备快照，普通数字/文字和已有日期/时长保持原实例。</summary>
    /// <param name="value">从准备布局捕获的原值与最终显示文字。</param>
    /// <param name="kind">已验证数据样式的语义。</param>
    /// <param name="preserveExcelComparisons">多段存在非零阈值时，早期日期的ODF数值偏移不能改变原条件含义。</param>
    /// <returns>原生类型值；无法等价表示的日历/时长保留已准备文字，绝不猜数或编造日期。</returns>
    internal static OdsCellValue Resolve(OdsCellValue value, OdsTemporalValueKind kind, bool preserveExcelComparisons = false)
    {
        if (value.PreserveText || kind == OdsTemporalValueKind.None || value.NumericValue is not double serial || !double.IsFinite(serial)) return value;
        if (kind == OdsTemporalValueKind.Time) return Duration(value, serial);
        // Excel的第0日和1900-02-29不是可编码为ODF date的真实日期；负数/越界也不能映射到另一天。
        if (serial < 1 || serial >= 2958466 || (serial >= 60 && serial < 61)
            || (serial < 61 && (preserveExcelComparisons || kind == OdsTemporalValueKind.DateWithWeekday))) return TextFallback(value);
        long days = (long)Math.Truncate(serial);
        long fraction = FractionTicks(serial, days);
        if (fraction == TimeSpan.TicksPerDay) { days++; fraction = 0; }
        if (days == 60 || days >= 2958466) return TextFallback(value);
        long ticks = new DateTime(1899, 12, 31).Ticks + (days < 60 ? days : days - 1) * TimeSpan.TicksPerDay + fraction;
        return new() { Text = value.Text, Runs = value.Runs, DateTimeValue = new DateTime(ticks, DateTimeKind.Unspecified) };
    }

    /// <summary>时间数值以天为单位，保留符号与累计天数，不套用Excel日历的虚构闰日；溢出采用准备文字。</summary>
    private static OdsCellValue Duration(OdsCellValue value, double serial)
    {
        double exclusiveDays = TimeSpan.MaxValue.Days + 1d;
        if (serial <= -exclusiveDays || serial >= exclusiveDays) return TextFallback(value);
        long days = (long)Math.Truncate(serial);
        try
        {
            long ticks = checked(days * TimeSpan.TicksPerDay + FractionTicks(serial, days));
            return new() { Text = value.Text, Runs = value.Runs, TimeSpanValue = TimeSpan.FromTicks(ticks) };
        }
        catch (OverflowException) { return TextFallback(value); }
    }

    /// <summary>整数天与小数天分开处理，避免把整个大序号乘ticks造成额外低位精度损失。</summary>
    private static long FractionTicks(double serial, long days) => (long)Math.Round((serial - days) * TimeSpan.TicksPerDay, MidpointRounding.ToEven);

    /// <summary>沿用准备好的最终显示，不生成不可表示的日期或让取模/溢出改变业务显示。</summary>
    private static OdsCellValue TextFallback(OdsCellValue value) => new() { Text = value.Text, Runs = value.Runs, PreserveText = true,
        NumericValue = value.NumericValue, DateTimeValue = value.DateTimeValue, TimeSpanValue = value.TimeSpanValue };
}
