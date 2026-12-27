using System.Globalization;
using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>时间与时长复用日期字段/字面量转换，但不把完整时长变成取模后的业务原值。</summary>
internal static class TimeExcelFormatResolver
{
    /// <summary>TimeOnly默认短时间；不能让日期字段或不等价低位进入钟表代码。</summary>
    internal static string? ClockFormat(TimeOnly value, ReportValueFormat? display)
        => DateExcelFormatResolver.ExcelFormat(string.IsNullOrEmpty(display?.Format) ? "t" : display.Format,
            new DateTime(2000, 1, 1).Add(value.ToTimeSpan()), timeOnly: true);

    /// <summary>原生可解析TimeSpan遵循DateTime显示；未转换的TimeSpan自定义h是24小时分量而不是12小时。</summary>
    internal static string? DurationFormat(TimeSpan value, ReportValueFormat? display)
    {
        if (!CanExport(value)) return null;
        TimeSpan clock = TimeSpan.FromTicks(value.Ticks % TimeSpan.TicksPerDay);
        if (display is not null && ReportValueFormatResolver.TryGetTimeSpanClock(value, out DateTime time))
            return DateExcelFormatResolver.ExcelFormat(display.Format, time, timeOnly: true);
        string format = string.IsNullOrEmpty(display?.Format) ? "c" : display.Format;
        // c/t/T为TimeSpan常量格式，含天数或七位小数的条件输出无法仅靠Excel普通日期码等价表示。
        if (format is "c" or "t" or "T")
        {
            if (value.Days != 0 || value.Ticks % TimeSpan.TicksPerSecond != 0) return null;
            format = @"hh\:mm\:ss";
        }
        else if (format == "g")
        {
            if (value.Days != 0 || value.Ticks % TimeSpan.TicksPerSecond != 0) return null;
            string expected = value.Hours.ToString(CultureInfo.InvariantCulture) + ":" + value.Minutes.ToString("D2", CultureInfo.InvariantCulture) + ":" + value.Seconds.ToString("D2", CultureInfo.InvariantCulture);
            if (value.ToString("g", CultureInfo.CurrentCulture) != expected) return null;
            format = @"h\:mm\:ss";
        }
        else if (format == "G") return null;
        return DateExcelFormatResolver.ExcelFormat(format, new DateTime(2000, 1, 1).Add(clock), timeOnly: true, durationHours: true);
    }

    /// <summary>1900系统负时间及超出日期范围会显示井号；保留文本，不发布伪合法时间值。</summary>
    internal static bool CanExport(TimeSpan value) => value >= TimeSpan.Zero && value.TotalDays < 2958466;
}
