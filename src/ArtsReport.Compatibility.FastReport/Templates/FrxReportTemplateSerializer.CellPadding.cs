using System.Globalization;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>原生普通文本与准备页的默认值一致，左右各留两个原生单位。旧产品的空留白需要单独保留。</summary>
    /// <param name="element">普通文本节点，显式四值优先。</param>
    /// <returns>毫米留白，旧版产品绘制路径返回空引用。</returns>
    private static ReportPadding? ParseTextPadding(XElement element)
    {
        if (GetString(element, "Padding") is { } value) return ParseNativePadding(value, "TextObject.Padding");
        if (GetBool(element, "ArtsReport.LegacyPadding", false)) return null;
        return new() { Left = FromFastReportUnits(2), Right = FromFastReportUnits(2) };
    }

    /// <summary>按左上右下顺序写出原生单位，空引用保留旧产品留白语义。</summary>
    /// <param name="element">新建的文本或表格单元格节点。</param>
    /// <param name="padding">模型中的毫米留白，空引用写为显式兼容标记。</param>
    private static void WritePadding(XElement element, ReportPadding? padding)
    {
        if (padding is null) element.SetAttributeValue("ArtsReport.LegacyPadding", true);
        else element.SetAttributeValue("Padding", FormatNativePadding(padding));
    }

    /// <summary>文本、表格和按角色独立设置的矩阵标题统一使用左上右下的原生单位。</summary>
    private static string FormatNativePadding(ReportPadding padding) => string.Join(", ",
        new[] { padding.Left, padding.Top, padding.Right, padding.Bottom }.Select(value => ToFastReportUnits(value).ToString("R", CultureInfo.InvariantCulture)));

    /// <summary>显式单格Padding按原生左上右下四值换算；不套图片历史容错，非法输入不能变成零留白。</summary>
    private static ReportPadding? ParseCellPadding(XElement cell, bool restoreNativeCellPadding)
    {
        string? text = GetString(cell, "Padding");
        if (text is null)
        {
            // null是产品旧绘制语义，不等同原生缺省Padding；只在宿主选择恢复且无产品标记时转换。
            if (!restoreNativeCellPadding || GetBool(cell, "ArtsReport.LegacyPadding", false)) return null;
            return new() { Left = FromFastReportUnits(2), Top = FromFastReportUnits(1), Right = FromFastReportUnits(2), Bottom = FromFastReportUnits(1) };
        }
        return ParseNativePadding(text, "TableCell.Padding");
    }

    /// <summary>模板单格与准备页文本共用原生四值留白解析，不复制换算/拒绝规则。</summary>
    private static ReportPadding ParseNativePadding(string text, string property)
    {
        string[] parts = text.Split(',', StringSplitOptions.TrimEntries);
        double[] values = new double[4];
        if (parts.Length != 4) throw new ReportTemplateSerializationException(property + "必须为左、上、右、下四个原生数值。");
        for (int index = 0; index < 4; index++)
        {
            if (!double.TryParse(parts[index], NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value) || value < 0)
                throw new ReportTemplateSerializationException(property + "必须为非负有限数值。");
            values[index] = FromFastReportUnits(value);
        }
        return new() { Left = values[0], Top = values[1], Right = values[2], Bottom = values[3] };
    }
}
