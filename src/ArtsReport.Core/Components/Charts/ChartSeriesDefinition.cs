using System.Text.Json.Serialization;
using System.Xml.Serialization;

namespace ArtsReport.Core;

/// <summary>
/// 定义图表中的一个命名数据系列；系列可以覆盖图表级数据源和分类表达式。
/// </summary>
public sealed class ChartSeriesDefinition
{
    /// <summary>获取或设置图例和导出器显示的系列名称。</summary>
    public string Name { get; set; } = "系列";

    /// <summary>获取或设置系列专用图表类型；为空时继承所属图表类型。</summary>
    public ChartKind? Kind { get; set; }

    /// <summary>获取或设置系列数值表达式。</summary>
    public string ValueExpression { get; set; } = string.Empty;

    /// <summary>获取或设置系列专用数据源名称；为空时继承所属图表的数据源。</summary>
    public string? DataSourceName { get; set; }

    /// <summary>获取或设置系列专用分类表达式；为空时继承所属图表的分类表达式。</summary>
    public string? CategoryExpression { get; set; }

    /// <summary>获取或设置系列颜色；为空时由渲染器自动分配。</summary>
    public string? Color { get; set; }

    /// <summary>获取或设置 FastReport 折线系列的数据点标记样式，例如 Circle、Square 或 Diamond。</summary>
    public string? MarkerStyle { get; set; }

    /// <summary>
    /// 获取或设置当前版本尚未强类型化的 FastReport 系列属性。键和值保持原始文本，
    /// 使商业版或第三方插件属性经过导入、JSON 保存和 FRX 写回后不会静默丢失。
    /// </summary>
    [XmlIgnore]
    public Dictionary<string, string> FrxOptions { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>获取或设置供 XML 模板序列化使用的 FRX 扩展属性键值列表。</summary>
    [JsonIgnore]
    [XmlArray("FrxOptions")]
    [XmlArrayItem("Option")]
    public ChartSeriesFrxOption[] FrxOptionItems
    {
        get => FrxOptions.OrderBy(option => option.Key, StringComparer.OrdinalIgnoreCase)
            .Select(option => new ChartSeriesFrxOption { Name = option.Key, Value = option.Value }).ToArray();
        set => FrxOptions = (value ?? []).Where(option => !string.IsNullOrWhiteSpace(option.Name))
            .GroupBy(option => option.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Last().Value ?? string.Empty, StringComparer.OrdinalIgnoreCase);
    }
}

/// <summary>表示 XML 模板中的单个 FastReport 图表系列扩展属性。</summary>
public sealed class ChartSeriesFrxOption
{
    /// <summary>获取或设置扩展属性名称。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>获取或设置扩展属性原始文本值。</summary>
    public string? Value { get; set; }
}
