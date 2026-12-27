using System.Runtime.CompilerServices;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    // 只缓存当前设计实例内的静态矩阵，悬停、缩放、调整静区无需反复编码。切换文档后旧模型可回收。
    private readonly ConditionalWeakTable<BarcodeObject, QrPreview> _qrPreviews = new();
    private sealed record QrPreview(string Value, QrErrorCorrectionLevel Level, BarcodeLayoutContent Content);

    /// <summary>与画布共用编码结果。表达式值必须留到正式预览求值，设计阶段不读取数据。</summary>
    internal BarcodeLayoutContent? GetStaticQrPreview(BarcodeObject code)
    {
        if (code.Kind != BarcodeKind.QrCode || !string.IsNullOrWhiteSpace(code.Expression) || code.Value is not { Length: <= 4096 }) return null;
        if (_qrPreviews.TryGetValue(code, out var preview) && preview.Value == code.Value && preview.Level == code.QrErrorCorrection)
            return preview.Content;
        var content = ReportPrimitiveContentFactory.CreateBarcode(code, code.Value);
        _qrPreviews.AddOrUpdate(code, new(code.Value, code.QrErrorCorrection, content));
        return content;
    }

    /// <summary>返回含四周静区的自动尺寸外框边长；没有可测矩阵时暂用设计框。</summary>
    internal double? GetQrPreviewSide(BarcodeObject code)
    {
        if (code.QrAutoZoom is null || GetStaticQrPreview(code) is not { } preview) return null;
        var size = BarcodeModuleMetrics.GetQrAutoSize(code, preview.MatrixSize);
        return size?.Side + 2 * size?.Inset;
    }

    /// <summary>固定框与自动尺寸切换都保留原宽高；非法倍数与迟到的编辑不会生成撤销节点。</summary>
    internal bool UpdateQrSizing(BarcodeObject code, double? zoom, bool quietZone)
    {
        if (!ReferenceEquals(SelectedComponent, code) || code.Kind != BarcodeKind.QrCode || code.IsLocked
            || zoom is double value && (!float.IsFinite((float)value) || (float)value <= 0)) return false;
        if (code.QrAutoZoom == zoom && code.QrQuietZone == quietZone) return true;
        CaptureEditSnapshot();
        code.QrAutoZoom = zoom;
        code.QrQuietZone = quietZone;
        MarkChanged();
        return true;
    }
}
