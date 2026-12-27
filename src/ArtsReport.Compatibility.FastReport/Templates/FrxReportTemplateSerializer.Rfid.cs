using System.Globalization;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>按 FastReport 存储区前缀写出数据与字段绑定。表达式使用自有扩展，不写设备授权。</summary>
    /// <param name="label">标签模型。</param>
    /// <param name="dataSource">用于转换表达式的报表带数据源。</param>
    /// <returns>待补充通用组件属性的节点。</returns>
    private static XElement CreateRfidElement(RFIDLabel label, string? dataSource)
    {
        ValidateRfid(label);
        var element = new XElement("RFIDLabel", new XAttribute("UseAdjustForEPC", label.UseAdjustForEPC));
        WriteBank("EpcBank", label.EpcBank);
        WriteBank("UserBank", label.UserBank);
        return element;

        void WriteBank(string prefix, RfidBank bank)
        {
            element.SetAttributeValue(prefix + ".DataFormat", bank.DataFormat == RfidBankFormat.Hex ? "Hex" : "ASCII");
            element.SetAttributeValue(prefix + ".Offset", bank.Offset);
            if (!string.IsNullOrEmpty(bank.Data)) element.SetAttributeValue(prefix + ".Data", bank.Data);
            if (!string.IsNullOrWhiteSpace(bank.DataColumn)) element.SetAttributeValue(prefix + ".DataColumn", bank.DataColumn);
            if (!string.IsNullOrWhiteSpace(bank.Expression))
                element.SetAttributeValue("ArtsReport." + prefix + ".Expression", string.IsNullOrWhiteSpace(dataSource)
                    ? bank.Expression : ToFrxCalculatedExpression(bank.Expression, dataSource));
        }
    }

    /// <summary>仅接受已实现的 EPC 和用户区配置。受限设备操作不得被静默丢弃或变成普通写入。</summary>
    /// <param name="element">原生 RFIDLabel 节点。</param>
    /// <returns>不带设备权限的标签模板。</returns>
    private static RFIDLabel MapRfid(XElement element)
    {
        if (element.Elements().Any(e => e.Name.LocalName != "Highlight"))
            throw new ReportTemplateSerializationException("RFID 标签内嵌对象尚不支持，请将图文放在标签的同级。");
        foreach (var attribute in element.Attributes())
        {
            string name = attribute.Name.LocalName;
            if (name.Contains("Password", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Lock", StringComparison.OrdinalIgnoreCase)
                || name.Contains("PermaLock", StringComparison.OrdinalIgnoreCase) || name.StartsWith("TIDBank", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("ReservedBank", StringComparison.OrdinalIgnoreCase) || name.Contains("RfidEncoding", StringComparison.OrdinalIgnoreCase)
                || name is "EpcFormat" or "ErrorHandle" or "ReadPower" or "WritePower" or "AdaptiveAntenna" or "RewriteEPCbank")
                throw new ReportTemplateSerializationException("RFID 标签包含不受支持的设备操作、受限存储区或凭据属性。");
            if ((name.StartsWith("EpcBank.", StringComparison.OrdinalIgnoreCase) || name.StartsWith("UserBank.", StringComparison.OrdinalIgnoreCase))
                && name is not ("EpcBank.Data" or "EpcBank.DataFormat" or "EpcBank.Offset" or "EpcBank.DataColumn"
                    or "UserBank.Data" or "UserBank.DataFormat" or "UserBank.Offset" or "UserBank.DataColumn"))
                throw new ReportTemplateSerializationException("RFID 存储区包含未知属性。");
        }
        bool adjust = false;
        if (GetString(element, "UseAdjustForEPC") is { } text && !bool.TryParse(text, out adjust))
            throw new ReportTemplateSerializationException("RFID 自动调整标志必须为布尔值。");
        var label = new RFIDLabel
        {
            UseAdjustForEPC = adjust,
            EpcBank = ReadBank("EpcBank", 2),
            UserBank = ReadBank("UserBank", 0),
        };
        ValidateRfid(label);
        ApplyCommonProperties(label, element, "RFIDLabel", 189, 37.8);
        return label;

        RfidBank ReadBank(string prefix, int defaultOffset)
        {
            int offset = defaultOffset;
            if (GetString(element, prefix + ".Offset") is { } raw &&
                !int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out offset))
                throw new ReportTemplateSerializationException("RFID 偏移必须是非负整数字。");
            return new()
            {
                Data = GetString(element, prefix + ".Data") ?? string.Empty,
                DataColumn = GetString(element, prefix + ".DataColumn"),
                Expression = NormalizeExpression(GetString(element, "ArtsReport." + prefix + ".Expression"), element),
                Offset = offset,
                DataFormat = GetString(element, prefix + ".DataFormat")?.ToUpperInvariant() switch
                {
                    null or "HEX" or "HEXADECIMAL" or "H" => RfidBankFormat.Hex,
                    "ASCII" or "A" => RfidBankFormat.Ascii,
                    _ => throw new ReportTemplateSerializationException("RFID 存储区仅支持纯十六进制或 ASCII。"),
                },
            };
        }
    }

    /// <summary>写入与读取均使用核心层的同一套严格校验。</summary>
    /// <param name="label">待检查标签。</param>
    private static void ValidateRfid(RFIDLabel label)
    {
        try { RfidBankEncoder.ValidateDefinition(label); }
        catch (InvalidDataException error) { throw new ReportTemplateSerializationException(error.Message, error); }
    }
}
