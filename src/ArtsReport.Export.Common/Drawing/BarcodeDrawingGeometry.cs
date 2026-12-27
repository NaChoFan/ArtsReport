using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Common;

/// <summary>条码视口内的相对矩形；单位由本次输出确定，不冒用毫米布局矩形表示像素或磅。</summary>
internal readonly record struct BarcodeModuleRectangle(double Left, double Top, double Width, double Height);

/// <summary>PNG/PDF/SVG共同消费的确定模块几何，不依赖Skia、浏览器、字体或编码器。</summary>
internal sealed class BarcodeDrawingGeometry
{
    private readonly BarcodeLayoutContent _barcode;
    private readonly double _width;
    private readonly double _height;
    private readonly double _moduleTotal;

    /// <summary>检查矩阵完整性并确定说明区；输出单位比例仅用于14磅说明区，不改变已准备模块。</summary>
    internal BarcodeDrawingGeometry(BarcodeLayoutContent barcode, double width, double height, double unitsPerPoint)
    {
        if (barcode.MatrixSize != 0 && !BarcodeModuleMetrics.IsValidMatrix(barcode.Kind, barcode.MatrixSize, barcode.Modules.Count))
            throw new ReportRenderingException("条码矩阵尺寸与已准备模块数量不一致。");
        if (!double.IsFinite(width) || !double.IsFinite(height) || !double.IsFinite(unitsPerPoint) || unitsPerPoint <= 0)
            throw new ReportRenderingException("条码输出视口及单位比例必须为有限范围。");
        _barcode = barcode; _width = Math.Max(0, width); _height = Math.Max(0, height);
        try { _moduleTotal = BarcodeModuleMetrics.GetTotalWidth(barcode); }
        catch (InvalidDataException error) { throw new ReportRenderingException(error.Message); }
        CaptionHeight = barcode.MatrixSize == 0 && barcode.Modules.Count > 0 && barcode.ShowText ? Math.Min(_height, 14 * unitsPerPoint) : 0;
    }

    /// <summary>最终说明区高度；二维码保持既有无下方说明语义，零高度视口没有说明区。</summary>
    internal double CaptionHeight { get; }

    /// <summary>说明区相对视口顶部的坐标，一维模块在此位置截止。</summary>
    internal double CaptionTop => _height - CaptionHeight;

    /// <summary>按最终黑模块惰性产生矩形；二维等比居中，一维合并连续黑条，不分配第二份模块矩阵。</summary>
    internal IEnumerable<BarcodeModuleRectangle> Rectangles()
    {
        if (_width <= 0 || _height <= 0 || _barcode.Modules.Count == 0) yield break;
        if (_barcode.MatrixSize > 0)
        {
            int count = _barcode.MatrixSize;
            int rows = _barcode.MatrixRows;
            double size = Math.Min(_width / count, _height / rows);
            double left = (_width - size * count) / 2, top = (_height - size * rows) / 2;
            for (int row = 0; row < rows; row++) for (int column = 0; column < count; column++)
                if (_barcode.Modules[row * count + column]) yield return new(left + column * size, top + row * size, size, size);
            yield break;
        }
        if (CaptionTop <= 0) yield break;
        double moduleWidth = _width / _moduleTotal, position = 0;
        for (int index = 0; index < _barcode.Modules.Count; index++)
        {
            double start = position; position += BarcodeModuleMetrics.GetWidth(_barcode, index);
            if (!_barcode.Modules[index]) continue;
            while (index + 1 < _barcode.Modules.Count && _barcode.Modules[index + 1]) position += BarcodeModuleMetrics.GetWidth(_barcode, ++index);
            yield return new(start * moduleWidth, 0, (position - start) * moduleWidth, CaptionTop);
        }
    }
}
