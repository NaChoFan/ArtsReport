using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    // 不接受没有模块却携带产品元数据的半快照；也不把尚未映射的原生外观当作“已冻结所以忽略”。
    private static readonly Lazy<HashSet<string>> NativeCode39Attributes = new(CreateNativeCode39Attributes);

    private static HashSet<string> CreateNativeCode39Attributes() => new HashSet<string>(StringComparer.Ordinal)
    { "Name", "Alias", "Left", "Top", "Width", "Height", "Visible", "Font", "Fill", "Border.Lines", "Border.Color", "Border.Width", "Border.Style",
        "Barcode", "Text", "ShowText", "Expression", "Barcode.CalcCheckSum", "Barcode.WideBarRatio", "Barcode.Trim", "Barcode.Color", "Barcode.Font",
        "Barcode.OneBarWidth", "Barcode.FitDevicePixels", "Angle", "Padding", "AutoSize", "Zoom", "HorzAlign", "HideIfNoData", "NoDataText", "AsBitmap", "ShowMarker" }
        .Concat(PreparedTextFlowAttributes).ToHashSet(StringComparer.Ordinal);

    /// <summary>恢复原生无标签Code39条形：使用原生缺省及已准备尺寸，不查询/执行表达式，不套旧模板缺省。</summary>
    private static LayoutComponent RestoreNativePreparedCode39(FpxPreparedXmlNode node, double left, double top, FpxLayoutReadContext context)
    {
        CancellationToken token = context.CancellationToken;
        token.ThrowIfCancellationRequested(); FpxValues.Attributes(node, NativeCode39Attributes.Value);
        if (node.Children.Count != 0 || node.SourcePrototype?.HasElements == true) throw FpxDiagnostics.At("FPX原生Code39复杂属性尚未恢复", node);
        FpxValues.Choice(node, "Barcode", "Code39"); FpxValues.Choice(node, "Border.Style", "Solid"); FpxValues.Choice(node, "HorzAlign", "Left", "Center", "Right");
        if (FpxValues.Boolean(node, "ShowText", true)) throw FpxDiagnostics.At("FPX原生Code39标签字体/文本区尚未恢复，请保留原文件", node);
        if (FpxValues.Number(node, "Angle", 0) != 0 || FpxValues.Boolean(node, "AsBitmap", false) || FpxValues.Boolean(node, "Barcode.FitDevicePixels", false))
            throw FpxDiagnostics.At("FPX原生Code39旋转/位图/设备像素选项尚未恢复", node);
        ValidateNativeCode39Padding(node);
        bool autoSize = FpxValues.Boolean(node, "AutoSize", true), trim = FpxValues.Boolean(node, "Barcode.Trim", true);
        _ = FpxValues.Boolean(node, "HideIfNoData", true); _ = FpxValues.Boolean(node, "ShowMarker", true);
        double zoom = FpxValues.Number(node, "Zoom", 1, true), oneBar = FpxValues.Number(node, "Barcode.OneBarWidth", 1.25, true);
        double ratio = FpxValues.Number(node, "Barcode.WideBarRatio", 2, true);
        if (zoom <= 0 || oneBar <= 0 || ratio is < 2 or > 3) throw FpxDiagnostics.At("FPX原生Code39比例/缩放/窄条宽度无效", node);
        string value = FpxValues.Text(node, "Text") ?? "12345678", encoded = trim ? value.Trim() : value;
        if (encoded.Length == 15 && encoded.StartsWith("RP", StringComparison.OrdinalIgnoreCase))
            throw FpxDiagnostics.At("FPX原生俄邮专用条码布局尚未恢复，不能当普通Code39绘制", node);
        bool checksum = FpxValues.Boolean(node, "Barcode.CalcCheckSum", true);
        // 使用最坏的旧展开计数预检，先于编码器分配；不允许一个64MiB正文扩成数亿模块。
        context.ReserveNativeBarcodeModules(encoded.Length == 0 ? 0 : ((long)encoded.Length + 2 + (checksum ? 1 : 0)) * 16, node);
        const string alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%";
        if (encoded.Any(character => !alphabet.Contains(character))) throw FpxDiagnostics.At("FPX原生Code39含未支持字符，拒绝改写为另一串数据", node);
        XElement element = new("BarcodeObject", node.Attributes.Select(pair => new XAttribute(pair.Key, pair.Value)));
        element.SetAttributeValue("Text", ""); element.Attribute("DataColumn")?.Remove(); element.Attribute("Expression")?.Remove();
        element.SetAttributeValue("Width", FpxValues.Text(node, "Width") ?? "0"); element.SetAttributeValue("Height", FpxValues.Text(node, "Height") ?? "0");
        BarcodeObject source = MapBarcode(element); source.Kind = BarcodeKind.Code39; source.Code39CalculateChecksum = checksum; source.Code39WideBarRatio = ratio; source.Code39Trim = trim;
        LayoutComponent result = CreatePreparedAppearance(node, source, left, top);
        result.Foreground = PreparedColor(node, "Barcode.Color", "#000000");
        BarcodeLayoutContent content;
        if (encoded.Length == 0 && !result.IsVisible) content = new() { Kind = BarcodeKind.Code39, Value = value, ShowText = false };
        else
        {
            if (encoded.Length == 0) throw FpxDiagnostics.At("FPX可见原生空条码的NoDataText绘制尚未恢复", node);
            content = ReportPrimitiveContentFactory.CreateBarcode(source, value);
            if (content.Modules.Count == 0 || content.DiagnosticMessage is not null) throw FpxDiagnostics.At("FPX原生Code39编码不能无损恢复", node);
            // 原生停止符后没有间隔；只移除已知编码器最后补的一个空模块，不改旧模板生成规则。
            content.Modules.RemoveAt(content.Modules.Count - 1); content.ModuleWidths?.RemoveAt(content.ModuleWidths.Count - 1);
            if (result.IsVisible && autoSize)
            {
                double expected = BarcodeModuleMetrics.GetTotalWidth(content) * oneBar * zoom;
                double actual = FpxValues.Number(node, "Width", 0, true);
                if (Math.Abs(actual - expected) > Math.Max(.001, expected * .000001)) throw FpxDiagnostics.At("FPX原生Code39自动尺寸与准备宽度矛盾，拒绝重新排版", node);
            }
        }
        token.ThrowIfCancellationRequested(); result.Content = content; return result;
    }

    private static void ValidateNativeCode39Padding(FpxPreparedXmlNode node)
    {
        ReportPadding padding;
        try { padding = ParseNativePadding(FpxValues.Text(node, "Padding") ?? "0,0,0,0", "BarcodeObject.Padding"); }
        catch (ReportTemplateSerializationException error) { throw FpxDiagnostics.At("FPX原生Code39留白无效", node, error); }
        if (padding.Left != 0 || padding.Top != 0 || padding.Right != 0 || padding.Bottom != 0) throw FpxDiagnostics.At("FPX原生Code39非零留白尚未恢复", node);
    }
}
