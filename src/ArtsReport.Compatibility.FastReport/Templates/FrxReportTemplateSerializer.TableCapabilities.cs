using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>
    /// 按原始层序读取普通表格单元格的直接子组件，坐标仍相对于当前格。
    /// 格式和高亮由所属文本的专用映射处理，其他未知内容沿用严格导入诊断。
    /// </summary>
    /// <param name="cell">保留文档、行号及数据带信息的源格节点。</param>
    /// <param name="options">本次导入的诊断集合和严格模式开关。</param>
    /// <returns>未经合并格可见性筛选的子组件，覆盖格也要完整回写。</returns>
    /// <exception cref="ReportTemplateSerializationException">严格模式遇到无法还原的内容时抛出。</exception>
    private static List<ReportComponent> MapTableCellComponents(XElement cell, ReportLoadOptions options)
    {
        List<ReportComponent> components = [];
        const string code = "FRX_TABLE_CELL_CONTENT_UNSUPPORTED";
        foreach (XElement child in cell.Elements())
        {
            if (child.Name == "Highlight" || child.Name == "Formats") continue;
            if (child.Name != "TextObject" && child.Name != "CheckBoxObject")
            {
                ReportUnsupported(child, options, code, "普通表格单元格仅支持内嵌文本和复选框，该子内容无法保留。");
                continue;
            }

            // 只映射叶组件，避免把更深层对象悄悄丢弃或误提升到单元格中。
            foreach (XElement nested in child.Elements())
            {
                if (child.Name == "TextObject" && (nested.Name == "Highlight" || nested.Name == "Formats")) continue;
                ReportUnsupported(nested, options, code, "单元格内嵌组件不支持此子内容，无法完整回写。");
            }
            ReportComponent component = child.Name == "TextObject" ? MapText(child, options) : MapCheckBox(child);
            // 只保留现有事件映射认识的绑定，禁止严格模式悄悄丢掉其他业务事件。
            foreach (XAttribute attribute in child.Attributes())
            {
                if (attribute.Name.LocalName.EndsWith("Event", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(attribute.Value)
                    && !component.ScriptEvents.Any(binding => attribute.Name == binding.EventName + "Event"))
                    ReportUnsupported(child, options, code, $"单元格内嵌组件的事件“{attribute.Name}”无法完整回写。");
            }
            components.Add(component);
        }
        return components;
    }

    /// <summary>完整官方模板暴露的未实现表格行为集中诊断；事件可保存不等于原生脚本构建已经执行。</summary>
    private static void AuditTableCapabilities(XElement table, ReportLoadOptions options)
    {
        if (!string.IsNullOrWhiteSpace(GetString(table, "ManualBuildEvent")))
            ReportUnsupported(table, options, "FRX_TABLE_MANUAL_BUILD_UNSUPPORTED", "原生ManualBuild动态表格构建尚未实现；会保留事件绑定，但不能把设计行列当作最终数据结果输出。");
        if (ReadTablePageOrder(table) == ReportTablePageOrder.Wrapped)
            ReportUnsupported(table, options, "FRX_TABLE_WRAPPED_UNSUPPORTED", "普通Table的Wrapped同页绕排尚未实现，保留声明但运行不能以其他顺序替代。");
        if (GetBool(table, "PrintOnParent", false) || GetBool(table, "AdjustSpannedCellsWidth", false))
            ReportUnsupported(table, options, "FRX_TABLE_PAGINATION_OPTION_UNSUPPORTED", "普通Table的PrintOnParent或AdjustSpannedCellsWidth运行语义尚未完整支持，请保留原始模板。");
        foreach (XElement cell in table.Elements("TableRow").SelectMany(row => row.Elements("TableCell")))
            if ((cell.Attribute("Border.Style") is { } uniformStyle && !uniformStyle.Value.Equals("Solid", StringComparison.OrdinalIgnoreCase))
                || cell.Attributes().Any(attribute => TableBorderSideNames.Any(side => attribute.Name.LocalName.StartsWith($"Border.{side}Line.", StringComparison.Ordinal))
                && !TableBorderSideNames.Any(side => attribute.Name.LocalName == $"Border.{side}Line.Color" || attribute.Name.LocalName == $"Border.{side}Line.Width"
                    || (attribute.Name.LocalName == $"Border.{side}Line.Style" && attribute.Value.Equals("Solid", StringComparison.OrdinalIgnoreCase)))))
                ReportUnsupported(cell, options, "FRX_TABLE_CELL_BORDER_UNSUPPORTED", "单元格通用或逐边非实线样式及其他未实现边框参数尚未贯通输出；颜色和宽度已支持，不将未实现样式当作实线成功。");
    }
}
