using System.Globalization;
using System.Buffers.Binary;
using System.Xml;
using ArtsReport.Layout;

namespace ArtsReport.Export.Excel;

/// <summary>把共享页面尺寸映射到 Excel 纸张设置，不依赖客户端默认打印纸张。</summary>
internal static class XlsxPageSettings
{
    /// <summary>标准纸张使用编号；自定义纸张返回打印设置部件。缺失或非法尺寸整页回退 A4。</summary>
    internal static byte[]? Write(XmlWriter writer, ReportLayoutPage? page, bool fitToPage)
    {
        double width = page?.Width ?? 0, height = page?.Height ?? 0;
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
            (width, height) = (210, 297);
        double shortSide = Math.Min(width, height), longSide = Math.Max(width, height);
        int? paperSize = Match(210, 297) ? 9 : Match(297, 420) ? 8 : Match(148, 210) ? 11
            : Match(215.9, 279.4) ? 1 : Match(215.9, 355.6) ? 5 : null;
        writer.WriteStartElement("pageSetup");
        byte[]? printerSettings = null;
        if (paperSize.HasValue) writer.WriteAttributeString("paperSize", paperSize.Value.ToString(CultureInfo.InvariantCulture));
        else
        {
            // Transitional SpreadsheetML 没有 paperWidth/paperHeight 属性，必须引用独立打印设置部件。
            printerSettings = CreatePrinterSettings(shortSide, longSide, width > height);
            writer.WriteAttributeString("paperSize", "0");
            writer.WriteAttributeString("usePrinterDefaults", "0");
            writer.WriteAttributeString("r", "id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships", "rId2");
        }
        writer.WriteAttributeString("orientation", width > height ? "landscape" : "portrait");
        writer.WriteAttributeString("fitToWidth", fitToPage ? "1" : "0");
        writer.WriteAttributeString("fitToHeight", fitToPage ? "1" : "0");
        if (!fitToPage) writer.WriteAttributeString("scale", "100");
        writer.WriteEndElement();
        return printerSettings;

        // 容忍布局单位转换的浮点尾差，不把明显不同的自定义纸张强行归入标准纸张。
        bool Match(double expectedWidth, double expectedHeight) =>
            Math.Abs(shortSide - expectedWidth) < .01 && Math.Abs(longSide - expectedHeight) < .01;
    }

    /// <summary>构造无私有驱动数据的 DEVMODEW 公共头，尺寸单位为0.1mm；只序列化数据，不调用 Windows API。</summary>
    private static byte[] CreatePrinterSettings(double width, double height, bool landscape)
    {
        double paperWidth = Math.Round(width * 10), paperLength = Math.Round(height * 10);
        if (paperWidth < 1 || paperLength < 1 || paperWidth > short.MaxValue || paperLength > short.MaxValue)
            throw new InvalidOperationException("XLSX 自定义纸张超出打印设置支持的0.1至3276.7毫米范围。");
        byte[] data = new byte[220];
        // DEVMODEW 字段偏移依据 wingdi.h：设备名64字节，版本/大小之后为字段位图和打印参数。
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(64), 0x0401);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(68), 220);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(72), 0x0000000F); // 方向、纸张编号、长度、宽度。
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(76), (short)(landscape ? 2 : 1));
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(80), (short)paperLength);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(82), (short)paperWidth);
        // dmPaperSize=0、dmDriverExtra=0：由长宽指定纸张，不绑定宿主上的任何打印机。
        return data;
    }
}
