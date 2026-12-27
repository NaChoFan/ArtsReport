using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using SkiaSharp;
using static ArtsReport.Export.Excel.OpenDocument.OdsNamespaces;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>消费共享最终模块几何，生成可缩放的原生矩形群组与独立说明文字，不重新编码条码值。</summary>
internal static class OdsBarcodeDrawing
{
    /// <summary>按物理毫米输出一维/矩阵及说明或准备诊断，组内不生成ODF禁止的子级z-index。</summary>
    /// <param name="component">最终字体/颜色、实体底色和选择性普通边框。</param>
    /// <param name="bounds">可见组件的绝对正尺寸毫米范围。</param>
    /// <param name="barcode">已准备模块、权重及显示文字，调用期间不得修改。</param>
    /// <param name="styles">本次工作簿唯一样式目录。</param>
    /// <param name="sheet">一基工作表序号。</param>
    /// <param name="order">零基混合图层序号。</param>
    /// <param name="token">模块物化之间合作取消。</param>
    /// <returns>原生draw:g及包含边框墨迹的占用，子形状按源顺序位于同一前景层。</returns>
    /// <exception cref="ReportRenderingException">模块、物理精度或未支持装饰不能忠实表达。</exception>
    internal static OdsDrawing Build(LayoutComponent component, LayoutRectangle bounds, BarcodeLayoutContent barcode, OdsStyleCatalog styles, int sheet, int order, CancellationToken token)
    {
        if (!double.IsFinite(bounds.Left) || !double.IsFinite(bounds.Top) || !double.IsFinite(bounds.Right) || !double.IsFinite(bounds.Bottom)
            || bounds.Left < 0 || bounds.Top < 0 || bounds.Width < .000002 || bounds.Height < .000002)
            throw new ReportRenderingException("ODS条码范围必须为非负有限毫米值，宽高须能在当前精度下表达。");
        OdsComponentBorderPlan borders = OdsComponentBorderPlan.Create(component, bounds);
        if (component.Background is { } background && !SKColor.TryParse(background, out _))
            throw new ReportRenderingException("ODS条码底色必须为有效的实体颜色。");
        if (component.Foreground is { } foreground && (!SKColor.TryParse(foreground, out SKColor color) || color.Alpha != 255))
            throw new ReportRenderingException("ODS条码当前只支持有效的不透明前景色。");
        BarcodeDrawingGeometry geometry = new(barcode, bounds.Width, bounds.Height, LayoutUnitConverter.MillimetersPerInch / ReportUnitConverter.PointsPerInch);
        ValidatePrecision(barcode, bounds, geometry);
        XElement group = new(Draw + "g", new XAttribute(Draw + "name", $"Barcode{sheet}_{order + 1}"),
            new XAttribute(Draw + "z-index", order), new XAttribute(Table + "table-background", "false"), new XElement(Svg + "title", barcode.DiagnosticMessage ?? barcode.Value));
        // 底色属于整个组件，须先于模块和说明绘制；不缩成矩阵正方形或转成业务格填色。
        if (component.Background is not null)
            group.Add(OdsDrawingWriter.Geometry(Draw + "rect", bounds, styles.BarcodeBar(component.Background)));
        string fill = styles.BarcodeBar(component.Foreground);
        foreach (BarcodeModuleRectangle rect in geometry.Rectangles())
        {
            token.ThrowIfCancellationRequested();
            group.Add(OdsDrawingWriter.Geometry(Draw + "rect", new(bounds.Left + rect.Left, bounds.Top + rect.Top, rect.Width, rect.Height), fill));
        }
        if (barcode.Modules.Count == 0)
            group.Add(TextFrame(bounds, barcode.DiagnosticMessage ?? barcode.Value, styles.BarcodeText(component, false), styles));
        else if (geometry.CaptionHeight > 0)
            group.Add(TextFrame(new(bounds.Left, bounds.Top + geometry.CaptionTop, bounds.Width, geometry.CaptionHeight), barcode.Value, styles.BarcodeText(component, true), styles));
        borders.AppendTo(group, styles, token);
        return new(borders.Bounds, group);
    }

    /// <summary>验证黑白最窄模块都不会在六位毫米舍入中消失；不改变共享几何或任意加宽条纹。</summary>
    /// <param name="barcode">已经由共享构造函数验证的最终模块。</param>
    /// <param name="bounds">实际毫米视口。</param>
    /// <param name="geometry">共享说明区与模块计划。</param>
    private static void ValidatePrecision(BarcodeLayoutContent barcode, LayoutRectangle bounds, BarcodeDrawingGeometry geometry)
    {
        if (barcode.Modules.Count == 0) return;
        double minimum = barcode.MatrixSize > 0 ? Math.Min(bounds.Width / barcode.MatrixSize, bounds.Height / barcode.MatrixRows)
            : bounds.Width / BarcodeModuleMetrics.GetTotalWidth(barcode) * (barcode.ModuleWidths?.Min() ?? 1);
        if (minimum < .000002 || geometry.CaptionTop is > 0 and < .000002)
            throw new ReportRenderingException("ODS条码最窄模块或条高低于当前毫米精度，不能吞掉白缝或输出零宽黑条。");
    }

    /// <summary>说明和诊断使用原生文字框，安全保留空格/换行；固定物理框的溢出由clip样式处理。</summary>
    /// <param name="bounds">说明或诊断区域。</param>
    /// <param name="value">已准备的显示文字，不作为公式/XML解析。</param>
    /// <param name="style">已登记的graphic字体和对齐样式。</param>
    /// <param name="styles">现有ODF文字规则共享目录。</param>
    /// <returns>含原生text:p的draw:frame。</returns>
    private static XElement TextFrame(LayoutRectangle bounds, string value, string style, OdsStyleCatalog styles)
    {
        XElement frame = OdsDrawingWriter.Geometry(Draw + "frame", bounds, style);
        frame.Add(new XElement(Draw + "text-box", OdsTextWriter.Paragraph(new() { Text = value, PreserveText = true }, styles))); return frame;
    }
}
