using System.Globalization;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Common;

public sealed partial class SvgReportExporter
{
    /// <summary>输出可缩放的最终模块而非条码文字；纯标记路径也可供浏览器使用，不引入Skia字体依赖。</summary>
    private static void AppendBarcode(StringBuilder builder, LayoutComponent component, BarcodeLayoutContent barcode, CancellationToken cancellationToken)
    {
        double x = Px(component.Bounds.Left), y = Px(component.Bounds.Top), width = Px(component.Bounds.Width), height = Px(component.Bounds.Height);
        if (!double.IsFinite(x) || !double.IsFinite(y)) throw new ReportRenderingException("条码输出位置必须为有限范围。");
        BarcodeDrawingGeometry geometry = new(barcode, width, height, 96d / 72);
        if (width <= 0 || height <= 0) return;
        // 本地视口负责裁剪和定位，不生成全局资源ID；多个对象/多页不会串用别的条码裁剪。
        builder.Append($"<svg class=\"barcode-vector\" x=\"{BarcodeNumber(x)}\" y=\"{BarcodeNumber(y)}\" width=\"{BarcodeNumber(width)}\" height=\"{BarcodeNumber(height)}\" viewBox=\"0 0 {BarcodeNumber(width)} {BarcodeNumber(height)}\" overflow=\"hidden\" role=\"img\" aria-label=\"{E($"{barcode.Kind} {barcode.Value}")}\">");
        builder.Append($"<title>{E(barcode.DiagnosticMessage ?? barcode.Value)}</title>");
        string color = component.Foreground ?? "#000000";
        foreach (BarcodeModuleRectangle rect in geometry.Rectangles())
        {
            cancellationToken.ThrowIfCancellationRequested();
            builder.Append($"<rect class=\"barcode-module\" x=\"{BarcodeNumber(rect.Left)}\" y=\"{BarcodeNumber(rect.Top)}\" width=\"{BarcodeNumber(rect.Width)}\" height=\"{BarcodeNumber(rect.Height)}\" fill=\"{C(color)}\"/>");
        }
        if (barcode.Modules.Count == 0) AppendText(builder, 0, 0, width, height, barcode.DiagnosticMessage ?? barcode.Value, color, component.FontSize ?? 10);
        else if (geometry.CaptionHeight > 0)
        {
            double size = ReportUnitConverter.PointsToPixels(component.FontSize ?? 10);
            builder.Append($"<svg class=\"barcode-caption\" y=\"{BarcodeNumber(geometry.CaptionTop)}\" width=\"{BarcodeNumber(width)}\" height=\"{BarcodeNumber(geometry.CaptionHeight)}\" overflow=\"hidden\">");
            builder.Append($"<text x=\"{BarcodeNumber(width / 2)}\" y=\"1\" fill=\"{C(color)}\" font-size=\"{BarcodeNumber(size)}\" font-family=\"{E(component.FontFamily ?? "Microsoft YaHei")}\" font-weight=\"{(component.Bold ? "bold" : "normal")}\" font-style=\"{(component.Italic ? "italic" : "normal")}\" text-anchor=\"middle\" dominant-baseline=\"hanging\" xml:space=\"preserve\">{E(barcode.Value)}</text></svg>");
        }
        builder.Append("</svg>");
    }

    // 模块坐标保留双精度，不能让普通界面三位小数格式把窄白缝舍入吞掉。
    private static string BarcodeNumber(double value) => value.ToString("R", CultureInfo.InvariantCulture);
}
