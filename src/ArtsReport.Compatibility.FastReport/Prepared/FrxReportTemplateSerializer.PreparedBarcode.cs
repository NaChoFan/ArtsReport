using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    private static readonly HashSet<string> PreparedBarcodeAttributes = new(StringComparer.Ordinal)
    { "Barcode", "Text", "ShowText", "Expression", "ArtsReport.BarcodeModules", "ArtsReport.BarcodeMatrixSize", "ArtsReport.BarcodeDiagnostic", "ArtsReport.BarcodeModuleWidths" };

    // 快照只接受正式写出名称，不能用模板导入时的模糊匹配或未知值回退替换原有条码。
    private static readonly string[] PreparedBarcodeNames = Enum.GetValues<BarcodeKind>().Select(MapBarcodeName).ToArray();

    /// <summary>恢复产品冻结模块，不把原生Code39缺省或Code128自动码集套入现有编码器冒充同一图形。</summary>
    internal static LayoutComponent RestorePreparedBarcode(FpxPreparedXmlNode node, double left, double top, FpxLayoutReadContext context)
    {
        CancellationToken token = context.CancellationToken;
        if (FpxValues.Text(node, "ArtsReport.BarcodeModules") is null) return RestoreNativePreparedCode39(node, left, top, context);
        FpxValues.Attributes(node, PrimitiveCommon.Value, PreparedBarcodeAttributes);
        if (node.Children.Count != 0 || node.SourcePrototype?.HasElements == true) throw FpxDiagnostics.At("FPX条码复杂属性尚未恢复", node);
        FpxValues.Choice(node, "Border.Style", "Solid");
        FpxValues.Choice(node, "Barcode", PreparedBarcodeNames);
        string bits = FpxValues.Text(node, "ArtsReport.BarcodeModules")
            ?? throw FpxDiagnostics.At("原生条码编码参数尚未完整恢复；缺少产品最终模块快照，拒绝重编码替代原图形", node);
        string value = FpxValues.Text(node, "Text") ?? throw FpxDiagnostics.At("FPX条码模块快照缺少最终Text", node);
        BarcodeKind kind = MapBarcodeKind(FpxValues.Text(node, "Barcode") ?? "Code39");
        int matrixSize = PreparedInteger(node, "ArtsReport.BarcodeMatrixSize", 0);
        List<bool> modules;
        try { modules = FpxBarcodeModules.Decode(bits, kind, matrixSize, token); }
        catch (InvalidDataException error) { throw FpxDiagnostics.At("FPX条码模块快照无效", node, error); }
        // MapBarcode仅复用外观/单位解码；不让方括号正文走模板表达式路由，也不套模板默认尺寸。
        XElement element = new("BarcodeObject", node.Attributes.Select(pair => new XAttribute(pair.Key, pair.Value)));
        element.SetAttributeValue("Text", ""); element.Attribute("DataColumn")?.Remove(); element.Attribute("Expression")?.Remove();
        element.SetAttributeValue("Width", FpxValues.Text(node, "Width") ?? "0"); element.SetAttributeValue("Height", FpxValues.Text(node, "Height") ?? "0");
        LayoutComponent result = CreatePreparedAppearance(node, MapBarcode(element), left, top);
        result.Content = new BarcodeLayoutContent { Kind = kind, Value = value, Modules = modules, MatrixSize = matrixSize,
            ShowText = FpxValues.Boolean(node, "ShowText", true), DiagnosticMessage = FpxValues.Text(node, "ArtsReport.BarcodeDiagnostic") };
        try { FpxBarcodeModules.DecodeWidths(FpxValues.Text(node, "ArtsReport.BarcodeModuleWidths"), (BarcodeLayoutContent)result.Content, token); }
        catch (InvalidDataException error) { throw FpxDiagnostics.At("FPX条码模块宽度快照无效", node, error); }
        FpxSnapshotMetadata.RestoreComponent(node, result); return result;
    }

    /// <summary>写出最终位序和诊断，而非设计期表达式；正式准备读取器回验后才触及调用方输出。</summary>
    private static XElement CreatePreparedBarcodeElement(LayoutComponent component, LayoutRectangle band, FpxReadBudget budget)
    {
        if (component.Content is not BarcodeLayoutContent barcode) throw new InvalidDataException("准备条码缺少对应布局内容。");
        string bits = FpxBarcodeModules.Encode(barcode, budget.CancellationToken);
        XElement element = new("BarcodeObject", new XAttribute("Barcode", MapBarcodeName(barcode.Kind)), new XAttribute("Text", barcode.Value),
            new XAttribute("ShowText", barcode.ShowText), new XAttribute("ArtsReport.BarcodeModules", bits), new XAttribute("ArtsReport.BarcodeMatrixSize", barcode.MatrixSize),
            new XAttribute("Fill", component.Background ?? "Transparent"), new XAttribute("Border.Color", component.BorderColor), FpxPreparedLayoutWriter.A("Border.Width", component.BorderWidth));
        if (barcode.DiagnosticMessage is not null) element.SetAttributeValue("ArtsReport.BarcodeDiagnostic", barcode.DiagnosticMessage);
        if (FpxBarcodeModules.EncodeWidths(barcode, budget.CancellationToken) is string widths) element.SetAttributeValue("ArtsReport.BarcodeModuleWidths", widths);
        WritePreparedFrame(element, component, band); FpxSnapshotMetadata.WriteComponent(element, component); return element;
    }
}
