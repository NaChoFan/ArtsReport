using System.Xml;
using System.Xml.Linq;
using System.Globalization;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>显式写出Code39校验设置，不能依赖与旧模板不同的原生true缺省；其他类型保留未启用的Code39偏好。</summary>
    private static XElement CreateBarcodeElement(BarcodeObject barcode, string? dataSource)
    {
        // 单字段沿用 Text="[表.字段]"。复合表达式写入独立属性，避免重开时把运算符当作静态正文。
        string? expression = barcode.Expression?.Trim();
        bool useExpression = !string.IsNullOrEmpty(expression) && !IsPureExpression(expression)
            && !expression.All(c => char.IsLetterOrDigit(c) || c is '_' or '.');
        string text = useExpression ? barcode.Value : ToFrxDataExpression(expression, dataSource) ?? barcode.Value;
        XElement element = new("BarcodeObject", new XAttribute("Text", text),
            new XAttribute("Barcode", MapBarcodeName(barcode.Kind)), new XAttribute("ShowText", barcode.ShowText));
        if (barcode.Angle != 0) element.SetAttributeValue("Angle", barcode.Angle);
        if (barcode.ExtendedPharmacode) element.SetAttributeValue("ArtsReport.ExtendedPharmacode", true);
        if (barcode.RecalculateCheckDigit)
        {
            element.SetAttributeValue("Barcode.CalcCheckSum", true);
            element.SetAttributeValue("ArtsReport.RecalculateCheckDigit", true);
        }
        if (useExpression)
        {
            AddAttribute(element, "Expression", string.IsNullOrWhiteSpace(dataSource) ? expression : ToFrxCalculatedExpression(expression, dataSource));
        }
        // 同时保留AddCommonAttributes的旧TextFill，原生消费者则读取专用Barcode.Color。
        AddAttribute(element, "Barcode.Color", NormalizeBarcodeColor(barcode.Foreground, null));
        // 原生条码字体与旧Font扩展并存；局部空值仍由既有继承标记保留。
        AddAttribute(element, "Barcode.Font", NormalizeBarcodeFont(FormatComponentFont(barcode)));
        if (barcode.Kind == BarcodeKind.Code39) element.SetAttributeValue("Barcode.CalcCheckSum", barcode.Code39CalculateChecksum);
        else if (barcode.Code39CalculateChecksum) element.SetAttributeValue("ArtsReport.Code39CalculateChecksum", true);
        if (barcode.Kind == BarcodeKind.Code39) element.SetAttributeValue("Barcode.WideBarRatio", barcode.Code39WideBarRatio.ToString("R", CultureInfo.InvariantCulture));
        else if (barcode.Code39WideBarRatio != 3) element.SetAttributeValue("ArtsReport.Code39WideBarRatio", barcode.Code39WideBarRatio.ToString("R", CultureInfo.InvariantCulture));
        if (barcode.Kind == BarcodeKind.Code39) element.SetAttributeValue("Barcode.Trim", barcode.Code39Trim);
        else if (!barcode.Code39Trim) element.SetAttributeValue("ArtsReport.Code39Trim", false);
        if (barcode.QrErrorCorrection != QrErrorCorrectionLevel.Low)
        {
            string level = barcode.QrErrorCorrection switch
            {
                QrErrorCorrectionLevel.Medium => "M",
                QrErrorCorrectionLevel.Quartile => "Q",
                QrErrorCorrectionLevel.High => "H",
                _ => throw new ReportTemplateSerializationException($"条码 {barcode.Name} 的 QR 纠错等级无效。"),
            };
            // 切换到其他码制后只写自有偏好，避免污染该码制的原生纠错属性。
            element.SetAttributeValue(barcode.Kind == BarcodeKind.QrCode ? "Barcode.ErrorCorrection" : "ArtsReport.QrErrorCorrection", level);
        }
        WriteTwoDimensionalOptions(element, barcode);
        return element;
    }

    /// <summary>固定尺寸及 PDF417 布局采用原生属性，自动矩形与切换码制后的偏好采用产品扩展。</summary>
    /// <param name="element">待写入的 FRX 条码元素。</param>
    /// <param name="barcode">未经过布局的模板条码及其设置。</param>
    private static void WriteTwoDimensionalOptions(XElement element, BarcodeObject barcode)
    {
        bool qr = barcode.Kind == BarcodeKind.QrCode;
        if (barcode.QrAutoZoom is double zoom)
        {
            if (qr) element.SetAttributeValue("AutoSize", true);
            element.SetAttributeValue(qr ? "Zoom" : "ArtsReport.QrAutoZoom", zoom.ToString("R", CultureInfo.InvariantCulture));
        }
        if (barcode.QrAutoZoom.HasValue || !barcode.QrQuietZone)
            element.SetAttributeValue(qr ? "Barcode.QuietZone" : "ArtsReport.QrQuietZone", barcode.QrQuietZone);
        bool matrix = barcode.Kind is BarcodeKind.DataMatrix or BarcodeKind.Gs1DataMatrix;
        if (barcode.DataMatrixSize != DataMatrixSymbolSize.Auto)
        {
            bool native = matrix && barcode.DataMatrixSize != DataMatrixSymbolSize.Rectangular;
            element.SetAttributeValue(native ? "Barcode.SymbolSize" : "ArtsReport.DataMatrixSize", barcode.DataMatrixSize);
        }
        bool pdf = barcode.Kind == BarcodeKind.Pdf417;
        if (barcode.Pdf417Columns != 0) element.SetAttributeValue(pdf ? "Barcode.Columns" : "ArtsReport.Pdf417Columns", barcode.Pdf417Columns);
        if (barcode.Pdf417Rows != 0) element.SetAttributeValue(pdf ? "Barcode.Rows" : "ArtsReport.Pdf417Rows", barcode.Pdf417Rows);
        if (pdf || barcode.Pdf417ErrorCorrection != 2)
            element.SetAttributeValue(pdf ? "Barcode.ErrorCorrection" : "ArtsReport.Pdf417ErrorCorrection", $"Level{barcode.Pdf417ErrorCorrection}");
        if (pdf || matrix && barcode.Value.Any(c => c > 127)) element.SetAttributeValue("Barcode.CodePage", 65001);
    }

    /// <summary>从模板或保留偏好恢复编码参数，显式的非法值给出属性位置。</summary>
    /// <param name="element">FRX 条码节点。</param>
    /// <param name="barcode">已确定类型的目标条码。</param>
    /// <exception cref="ReportTemplateSerializationException">固定尺寸、行列、纠错等级无效。</exception>
    private static void ReadTwoDimensionalOptions(XElement element, BarcodeObject barcode)
    {
        ReadQrSize(element, barcode);
        bool matrix = barcode.Kind is BarcodeKind.DataMatrix or BarcodeKind.Gs1DataMatrix;
        XAttribute? size = (matrix ? element.Attribute("Barcode.SymbolSize") : null) ?? element.Attribute("ArtsReport.DataMatrixSize");
        if (size is not null)
        {
            if (!Enum.TryParse(size.Value, true, out DataMatrixSymbolSize format) || !Enum.IsDefined(format)
                || !string.Equals(format.ToString(), size.Value.Trim(), StringComparison.OrdinalIgnoreCase))
                throw BarcodeSettingError(element, size, "FRX_DATAMATRIX_SIZE_INVALID", "Data Matrix 应使用 Auto 或明确的 Size行x列规格。");
            barcode.DataMatrixSize = format;
        }
        bool pdf = barcode.Kind == BarcodeKind.Pdf417;
        barcode.Pdf417Columns = ReadPdf417Option(element, pdf ? "Barcode.Columns" : "ArtsReport.Pdf417Columns", 30);
        barcode.Pdf417Rows = ReadPdf417Option(element, pdf ? "Barcode.Rows" : "ArtsReport.Pdf417Rows", 90);
        barcode.Pdf417ErrorCorrection = ReadPdf417Option(element, pdf ? "Barcode.ErrorCorrection" : "ArtsReport.Pdf417ErrorCorrection", 8);
    }

    /// <summary>只对显式缩放或开启自动尺寸的 QR 恢复模块大小。未指定这两项时保留旧模板的设计框。</summary>
    /// <param name="element">包含原生尺寸设置或切换码制后保留偏好的条码节点。</param>
    /// <param name="barcode">已确定码制的目标条码。</param>
    /// <exception cref="ReportTemplateSerializationException">缩放倍数不是正有限数。</exception>
    private static void ReadQrSize(XElement element, BarcodeObject barcode)
    {
        bool qr = barcode.Kind == BarcodeKind.QrCode;
        barcode.QrQuietZone = GetBool(element, qr ? "Barcode.QuietZone" : "ArtsReport.QrQuietZone", true);
        if (qr && !GetBool(element, "AutoSize", true)) return;
        string name = qr ? "Zoom" : "ArtsReport.QrAutoZoom";
        if (element.Attribute(name) is not XAttribute attribute)
        {
            if (qr && GetBool(element, "AutoSize", false)) barcode.QrAutoZoom = 1;
            return;
        }
        if (GetNullableDouble(element, name) is not double zoom || !float.IsFinite((float)zoom) || (float)zoom <= 0)
            throw BarcodeSettingError(element, attribute, "FRX_QR_ZOOM_INVALID", "QR 自动缩放倍数须为单精度范围内的正有限数。");
        barcode.QrAutoZoom = zoom;
    }

    /// <summary>检查 PDF417 的整数选项，保留原生 Level 前缀和未指定布局的零。</summary>
    /// <param name="element">供错误定位的原始节点。</param>
    /// <param name="name">原生或产品保留属性名。</param>
    /// <param name="maximum">行数、列数或纠错级别各自允许的上限。</param>
    /// <returns>检查后的整数配置。</returns>
    /// <exception cref="ReportTemplateSerializationException">值不是整数或超出选项范围。</exception>
    private static int ReadPdf417Option(XElement element, string name, int maximum)
    {
        bool level = maximum == 8;
        if (element.Attribute(name) is not XAttribute attribute) return level ? 2 : 0;
        string text = attribute.Value.Trim();
        if (level && text.Equals("Auto", StringComparison.OrdinalIgnoreCase)) return 2;
        if (level && text.StartsWith("Level", StringComparison.OrdinalIgnoreCase)) text = text[5..];
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value <= maximum
            && !(maximum == 90 && value is 1 or 2)) return value;
        throw BarcodeSettingError(element, attribute, "FRX_PDF417_SETTING_INVALID", "PDF417 行数为 3 至 90，列数为 1 至 30，行列零为自动，纠错等级为 0 至 8。");
    }

    /// <summary>兼容原生 QR 单字母等级和早期模板保存的枚举名称，其他码制只读取自有偏好。</summary>
    /// <param name="element">含原始对象名与属性位置的条码节点。</param>
    /// <param name="kind">已确定的码制，防止把其他码制的同名配置当作 QR 纠错参数。</param>
    /// <returns>已确认的等级，未声明时使用低纠错。</returns>
    /// <exception cref="ReportTemplateSerializationException">明确声明的 QR 等级无效时，报告对象和属性位置。</exception>
    private static QrErrorCorrectionLevel ReadQrCorrection(XElement element, BarcodeKind kind)
    {
        string name = kind == BarcodeKind.QrCode ? "Barcode.ErrorCorrection" : "ArtsReport.QrErrorCorrection";
        if (element.Attribute(name) is not XAttribute attribute) return QrErrorCorrectionLevel.Low;
        return attribute.Value.Trim().ToUpperInvariant() switch
        {
            "L" or "LOW" or "0" => QrErrorCorrectionLevel.Low,
            "M" or "MEDIUM" or "1" => QrErrorCorrectionLevel.Medium,
            "Q" or "QUARTILE" or "2" => QrErrorCorrectionLevel.Quartile,
            "H" or "HIGH" or "3" => QrErrorCorrectionLevel.High,
            _ => throw BarcodeSettingError(element, attribute, "FRX_QR_CORRECTION_INVALID", "QR 纠错等级必须为 L、M、Q 或 H。"),
        };
    }

    /// <summary>检查条码专用字体是否有名称和正有限字号，再复用通用字体字段解析/格式化。</summary>
    /// <param name="value">Barcode.Font组合字符串，或由既有格式化器生成的自有局部字体；null表示不固化样式。</param>
    /// <returns>去除首尾空白的可用值；缺失名称、非有限/非正字号返回null，读取时回退旧Font。</returns>
    private static string? NormalizeBarcodeFont(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string font = value.Trim();
        if (string.IsNullOrWhiteSpace(font.Split(',')[0])) return null;
        double size = ParseFontSize(font, 10);
        return double.IsFinite(size) && size > 0 ? font : null;
    }

    /// <summary>把条码专用颜色适配为既有规范；透明前景必须保留零alpha，不能以null触发默认黑色。</summary>
    /// <param name="value">原生Barcode.Color或自有前景，支持明确十六进制、RGB/ARGB字节及固定命名色。</param>
    /// <param name="defaultValue">缺失、未知/系统色或非法输入时保留的旧颜色；null保持样式继承。</param>
    /// <returns>完整RGB/ARGB十六进制颜色；透明名称对应零alpha白色，其他颜色委托原NormalizeColor。</returns>
    private static string? NormalizeBarcodeColor(string? value, string? defaultValue)
    {
        if (string.IsNullOrWhiteSpace(value)) return defaultValue;
        string candidate = value.Trim();
        if (candidate.StartsWith('#'))
        {
            if (candidate.Length is not (4 or 5 or 7 or 9) || !candidate.Skip(1).All(Uri.IsHexDigit)) return defaultValue;
            // 自有短写先扩为完整通道，再交统一解析器；不改变其他组件的颜色规则。
            if (candidate.Length is 4 or 5) candidate = "#" + string.Concat(candidate.Skip(1).Select(channel => $"{channel}{channel}"));
        }
        string? normalized = NormalizeColor(candidate, string.Empty);
        // 统一解析器以null表达Transparent无填充；条码前景改用显式透明值，避免默认色回退。
        if (normalized is null) return "#00ffffff";
        return normalized.Length is 7 or 9 && normalized[0] == '#' && normalized.Skip(1).All(Uri.IsHexDigit)
            ? normalized
            : defaultValue;
    }

    /// <summary>本阶段只映射显式校验位，未声明继续旧产品false；完整原生缺省/宽窄比迁移另行处理，不能暗改旧FRX。</summary>
    private static bool ReadCode39Checksum(XElement element, BarcodeKind kind)
    {
        bool? native = ReadChecksumFlag(element, "Barcode.CalcCheckSum"), retained = ReadChecksumFlag(element, "ArtsReport.Code39CalculateChecksum");
        if (kind == BarcodeKind.Code39 && native.HasValue && retained.HasValue && native != retained)
            throw BarcodeSettingError(element, element.Attribute("Barcode.CalcCheckSum")!, "FRX_CODE39_CHECKSUM_CONFLICT", "Code39原生校验设置与产品保留设置矛盾。");
        return retained ?? (kind == BarcodeKind.Code39 ? native : null) ?? false;
    }

    private static bool? ReadChecksumFlag(XElement element, string name, string code = "FRX_CODE39_CHECKSUM_INVALID")
    {
        if (element.Attribute(name) is not XAttribute attribute) return null;
        if (bool.TryParse(attribute.Value, out bool value)) return value;
        throw BarcodeSettingError(element, attribute, code, "Code39布尔设置必须为true或false。");
    }

    private static ReportTemplateSerializationException BarcodeSettingError(XElement element, XAttribute attribute, string code, string message)
    {
        IXmlLineInfo location = attribute;
        return new($"{code}：BarcodeObject[{element.Attribute("Name")?.Value}]/@{attribute.Name}（第{location.LineNumber}行，第{location.LinePosition}列），{message}");
    }

    /// <summary>显式比例精确读取；缺省3不暗改旧模板，非Code39只读取产品保留偏好。</summary>
    private static double ReadCode39Ratio(XElement element, BarcodeKind kind)
    {
        double? Read(string name)
        {
            if (element.Attribute(name) is not XAttribute attribute) return null;
            if (double.TryParse(attribute.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) && value is >= 2 and <= 3) return value;
            throw BarcodeSettingError(element, attribute, "FRX_CODE39_RATIO_INVALID", "Code39比例须为2至3的有限数。");
        }
        double? native = kind == BarcodeKind.Code39 ? Read("Barcode.WideBarRatio") : null, retained = Read("ArtsReport.Code39WideBarRatio");
        if (native.HasValue && retained.HasValue && native != retained) throw BarcodeSettingError(element, element.Attribute("Barcode.WideBarRatio")!, "FRX_CODE39_RATIO_CONFLICT", "Code39比例声明矛盾。");
        return retained ?? native ?? 3;
    }

    private static bool ReadCode39Trim(XElement element, BarcodeKind kind)
    {
        bool? native = kind == BarcodeKind.Code39 ? ReadChecksumFlag(element, "Barcode.Trim", "FRX_CODE39_TRIM_INVALID") : null;
        bool? retained = ReadChecksumFlag(element, "ArtsReport.Code39Trim", "FRX_CODE39_TRIM_INVALID");
        if (native.HasValue && retained.HasValue && native != retained) throw BarcodeSettingError(element, element.Attribute("Barcode.Trim")!, "FRX_CODE39_TRIM_CONFLICT", "Code39空白设置矛盾。");
        return retained ?? native ?? true;
    }
}
