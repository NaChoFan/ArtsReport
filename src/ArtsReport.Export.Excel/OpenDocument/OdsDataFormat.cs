namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>已登记的数据格式引用，文字分支由格级类型条件选择，不把不同类型数据根互相映射。</summary>
/// <param name="DefaultName">默认数字/日期/时间的公共数据样式名。</param>
/// <param name="TextName">第四文字段的公共text-style名；没有该段时为null。</param>
internal sealed record OdsDataFormat(string DefaultName, string? TextName = null)
{
    /// <summary>获取混合单位需要的数值格条件，顺序与原数字段一致；普通同类格式为空，继续使用既有数据映射。</summary>
    internal IReadOnlyList<OdsCellFormatMap> NumericMaps { get; init; } = [];

    /// <summary>获取按实际命中段编码日期/时长的规则；普通数字格式不分配该计划。</summary>
    internal OdsTemporalValuePlan? TemporalPlan { get; init; }
}
