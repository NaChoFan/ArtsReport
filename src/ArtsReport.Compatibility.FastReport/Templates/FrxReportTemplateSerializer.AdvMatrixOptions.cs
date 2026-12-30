using System.Xml.Linq;
using ArtsReport.Core;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>保存可再次编辑的高级矩阵配置。产品扩展只携带轴定义、显示和交互开关，绝不保存运行数据。</summary>
    /// <param name="config">当前矩阵的高级选项。</param>
    /// <returns>与普通矩阵角色模板并列的配置节点。</returns>
    private static XElement WriteAdvancedOptions(MatrixAdvancedOptions config) => new("ArtsReport.Advanced",
        OptionalAttribute("SecondaryExpression", config.SecondaryExpression),
        new XAttribute("PrimaryTitle", config.PrimaryTitle),
        new XAttribute("SecondaryTitle", config.SecondaryTitle),
        string.IsNullOrWhiteSpace(config.SecondaryHeaderBackground) ? null : new XAttribute("SecondaryHeaderBackground", config.SecondaryHeaderBackground),
        new XAttribute("TopCount", config.TopCount),
        new XAttribute("ShowTopItems", config.ShowTopItems),
        new XAttribute("ShowTopTotal", config.ShowTopTotal),
        new XAttribute("ShowOtherItems", config.ShowOtherItems),
        new XAttribute("ShowOtherTotal", config.ShowOtherTotal),
        new XAttribute("OtherTitle", config.OtherTitle),
        config.OtherHeaderPadding is { } padding ? new XAttribute("OtherHeaderPadding", FormatNativePadding(padding)) : null,
        new XAttribute("ShowItemCount", config.ShowItemCount),
        new XAttribute("NumberChildren", config.NumberChildren),
        new XAttribute("CollapseChildren", config.CollapseChildren),
        new XAttribute("AllowRowCollapse", config.AllowRowCollapse),
        new XAttribute("AllowColumnCollapse", config.AllowColumnCollapse),
        new XAttribute("AllowSort", config.AllowSort),
        OptionalAttribute("SortButtonName", config.SortButtonName),
        new XAttribute("ShowProgress", config.ShowProgress),
        new XAttribute("ProgressColor", config.ProgressColor),
        new XAttribute("ShowTrend", config.ShowTrend),
        new XAttribute("TrendHeight", config.TrendHeight),
        new XAttribute("Wrapped", config.Wrapped),
        new XAttribute("WrappedGap", config.WrappedGap));

    /// <summary>还原本产品写出的高级分组和交互设置。计算前仍须校验轴数、关系与上限。</summary>
    /// <param name="element">保存时创建的配置节点。</param>
    /// <returns>仅包含设计值的高级选项。</returns>
    private static MatrixAdvancedOptions ReadAdvancedOptions(XElement element) => new()
    {
        SecondaryExpression = GetString(element, "SecondaryExpression"),
        PrimaryTitle = GetString(element, "PrimaryTitle") ?? "主分组",
        SecondaryTitle = GetString(element, "SecondaryTitle") ?? "排名",
        SecondaryHeaderBackground = GetString(element, "SecondaryHeaderBackground"),
        TopCount = GetNullableInt(element, "TopCount") ?? 0,
        ShowTopItems = GetBool(element, "ShowTopItems", true),
        ShowTopTotal = GetBool(element, "ShowTopTotal", false),
        ShowOtherItems = GetBool(element, "ShowOtherItems", false),
        ShowOtherTotal = GetBool(element, "ShowOtherTotal", true),
        OtherTitle = GetString(element, "OtherTitle") ?? "其他",
        OtherHeaderPadding = GetString(element, "OtherHeaderPadding") is { } padding ? ParseNativePadding(padding, "OtherHeaderPadding") : null,
        ShowItemCount = GetBool(element, "ShowItemCount", false),
        NumberChildren = GetBool(element, "NumberChildren", false),
        CollapseChildren = GetBool(element, "CollapseChildren", false),
        AllowRowCollapse = GetBool(element, "AllowRowCollapse", false),
        AllowColumnCollapse = GetBool(element, "AllowColumnCollapse", false),
        AllowSort = GetBool(element, "AllowSort", false),
        SortButtonName = GetString(element, "SortButtonName"),
        ShowProgress = GetBool(element, "ShowProgress", false),
        ProgressColor = GetString(element, "ProgressColor") ?? "#97BDFD",
        ShowTrend = GetBool(element, "ShowTrend", false),
        TrendHeight = GetDouble(element, "TrendHeight", 19.5),
        Wrapped = GetBool(element, "Wrapped", false),
        WrappedGap = GetDouble(element, "WrappedGap", 0),
    };
}
