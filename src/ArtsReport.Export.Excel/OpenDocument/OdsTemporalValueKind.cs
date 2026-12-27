namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>已登记数据样式的时间含义，用于按目标语义编码数值，不再逐格重新解析格式。</summary>
internal enum OdsTemporalValueKind
{
    /// <summary>普通数值或未指定数据格式。</summary>
    None,
    /// <summary>Excel1900日期序号，对应真实公历日期。</summary>
    Date,
    /// <summary>含星期字段的日期，早期Excel星期兼容规则不能冒充公历。</summary>
    DateWithWeekday,
    /// <summary>以天为单位的钟表或累计时长，与日历闰日规则无关。</summary>
    Time
}
