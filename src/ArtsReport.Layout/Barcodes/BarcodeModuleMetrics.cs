using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>各输出和准备快照共用的条码宽度契约；只计算最终几何，不取数、编码或引用绘图库。</summary>
public static class BarcodeModuleMetrics
{
    /// <summary>按编码的真实模块数计算二维码墨迹边长和每侧静区，供布局与设计画布共同使用。</summary>
    /// <param name="source">二维码的自动尺寸与静区设置。</param>
    /// <param name="matrixSize">编码结果每行的模块数，不含静区。</param>
    /// <returns>以毫米为单位的边长和单侧留白；固定框、非二维码或未完成编码时为空。</returns>
    public static (double Side, double Inset)? GetQrAutoSize(BarcodeObject source, int matrixSize)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Kind != BarcodeKind.QrCode || source.QrAutoZoom is not double zoom || matrixSize <= 0) return null;
        double module = LayoutUnitConverter.PixelsToMillimeters(4 * zoom);
        return (matrixSize * module, source.QrQuietZone ? 4 * module : 0);
    }

    /// <summary>判断条码是否需要按真实行列存储图案，供布局、设计器和准备快照统一使用。</summary>
    /// <param name="kind">条码编码类型。</param>
    /// <returns>多行码、矩阵码及需要固定高度的截短型返回真，其余一维码返回假。</returns>
    public static bool IsMatrixKind(BarcodeKind kind) => kind is BarcodeKind.QrCode or BarcodeKind.DataMatrix or BarcodeKind.Gs1DataMatrix
        or BarcodeKind.Pdf417 or BarcodeKind.Gs1DataBarStacked or BarcodeKind.Gs1DataBarStackedOmnidirectional
        or BarcodeKind.Gs1DataBarExpandedStacked or BarcodeKind.Gs1DataBarTruncated;

    /// <summary>检查矩阵没有不完整的行。传统方形内容继续严格比对边长，矩形按码制尺寸校验。</summary>
    /// <param name="kind">快照中的码制。</param>
    /// <param name="columns">每行列数，必须大于零。</param>
    /// <param name="count">全部行的模块总数。</param>
    /// <returns>矩阵可由指定形状完整表示时返回真。</returns>
    public static bool IsValidMatrix(BarcodeKind kind, int columns, int count)
    {
        if (columns <= 0 || count <= 0 || count % columns != 0) return false;
        int rows = count / columns;
        return kind switch
        {
            BarcodeKind.Gs1DataBarStacked => columns == 50 && rows == 13,
            BarcodeKind.Gs1DataBarTruncated => columns == 96 && rows == 13,
            BarcodeKind.Gs1DataBarStackedOmnidirectional => columns == 50 && rows == 69,
            BarcodeKind.Gs1DataBarExpandedStacked => columns == 53 && rows == 71 ||
                columns == 102 && rows is >= 71 and <= 219 && (rows + 3) % 37 == 0,
            BarcodeKind.DataMatrix or BarcodeKind.Gs1DataMatrix =>
                rows == columns || (rows, columns) is (8, 18 or 32) or (12, 26 or 36) or (16, 36 or 48),
            BarcodeKind.Pdf417 => columns is >= 86 and <= 579 && (columns - 69) % 17 == 0
                && rows is >= 9 and <= 270 && rows % 3 == 0 && (columns - 69) / 17 * (rows / 3) <= 928,
            _ => rows == columns
        };
    }

    /// <summary>验证矩阵完整性/可选一维权重并返回总相对宽度；不匹配、二维权重或非有限/非正/极端权重明确拒绝。</summary>
    /// <param name="content">已准备条码；调用期间不得修改模块或宽度集合。</param>
    /// <returns>总相对宽度，空模块为0；无权重时为模块数量。</returns>
    public static double GetTotalWidth(BarcodeLayoutContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.MatrixSize != 0 && !IsValidMatrix(content.Kind, content.MatrixSize, content.Modules.Count))
            throw new InvalidDataException("条码矩阵尺寸与模块数量不一致。");
        if (content.ModuleWidths is not { } widths) return content.Modules.Count;
        if (content.MatrixSize != 0 || widths.Count != content.Modules.Count) throw new InvalidDataException("条码相对宽度必须与一维模块逐个对应。");
        double total = 0;
        foreach (double width in widths)
        {
            if (!double.IsFinite(width) || width is < .000001 or > 1_000_000) throw new InvalidDataException("条码相对宽度必须在0.000001至1000000的有限范围内。");
            total += width;
        }
        if (!double.IsFinite(total)) throw new InvalidDataException("条码相对总宽度超出有限范围。");
        return total;
    }

    /// <summary>取得单模块相对宽度；调用方先用GetTotalWidth验证集合，之后按同一不可变快照顺序访问。</summary>
    /// <param name="content">已验证的准备内容。</param>
    /// <param name="index">模块索引。</param>
    /// <returns>指定权重，未声明时为1。</returns>
    public static double GetWidth(BarcodeLayoutContent content, int index) => content.ModuleWidths?[index] ?? 1;
}
