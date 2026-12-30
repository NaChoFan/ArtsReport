using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout.Tables.ManualBuild;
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
            bool fieldPicture = child.Name == "PictureObject" && !string.IsNullOrWhiteSpace(GetString(child, "DataColumn"))
                && child.Attribute("ImageLocation") is null && child.Attribute("Image") is null
                && child.Attribute("ImageSourceExpression") is null;
            if (child.Name != "TextObject" && child.Name != "CheckBoxObject" && child.Name != "BarcodeObject" && !fieldPicture)
            {
                ReportUnsupported(child, options, code, "普通表格单元格仅支持内嵌文本、复选框、条码和字段图片，该子内容无法保留。");
                continue;
            }

            // 只映射叶组件，避免把更深层对象悄悄丢弃或误提升到单元格中。
            foreach (XElement nested in child.Elements())
            {
                if (child.Name == "TextObject" && (nested.Name == "Highlight" || nested.Name == "Formats")) continue;
                ReportUnsupported(nested, options, code, "单元格内嵌组件不支持此子内容，无法完整回写。");
            }
            ReportComponent component = child.Name.LocalName switch
            {
                "PictureObject" => MapPicture(child),
                "BarcodeObject" => MapBarcode(child, options),
                "TextObject" => MapText(child, options),
                _ => MapCheckBox(child),
            };
            // 动态表格的当前行源可能与外层带不同，保留 DataColumn 中指定的表名以支持多次保存和重开。
            if (component is PictureObject picture) picture.Source = GetString(child, "DataColumn")!.Trim().Trim('[', ']');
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
        string? handler = GetString(table, "ManualBuildEvent");
        XElement? root = table.Document?.Root;
        var plan = string.IsNullOrWhiteSpace(handler) || root is null ? null : ManualTableParser.Parse(root.Element("ScriptText")?.Value
            ?? root.Attribute("ScriptText")?.Value, GetString(table, "Name") ?? "TableObject", handler,
            root.Descendants("TableObject").Where(item => !string.IsNullOrWhiteSpace(GetString(item, "ManualBuildEvent")))
                .Select(item => (GetString(item, "Name") ?? "TableObject", GetString(item, "ManualBuildEvent")!)));
        if (!string.IsNullOrWhiteSpace(handler) && plan is null)
            ReportUnsupported(table, options, "FRX_TABLE_MANUAL_BUILD_UNSUPPORTED", "无法将 ManualBuild 完整识别为受支持的行列构建规则，保留事件但拒绝按静态表输出。");
        if (ReadTablePageOrder(table) == ReportTablePageOrder.Wrapped && plan?.ByColumn != true)
            ReportUnsupported(table, options, "FRX_TABLE_WRAPPED_UNSUPPORTED", "同页绕排仅支持按列构建的动态表格，保留声明但运行不能以其他顺序替代。");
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
