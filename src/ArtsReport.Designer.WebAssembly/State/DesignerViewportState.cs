namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>
/// 管理设计器画布缩放以及毫米和屏幕像素之间的统一换算。
/// </summary>
public sealed class DesignerViewportState
{
    private const double BasePixelsPerMillimeter = 3.2;
    private double _zoomPercent = 100;

    /// <summary>当缩放比例发生变化时触发。</summary>
    public event Action? Changed;

    /// <summary>获取当前缩放百分比，范围为 25% 到 400%。</summary>
    public double ZoomPercent => _zoomPercent;

    /// <summary>获取当前每毫米对应的屏幕像素数。</summary>
    public double PixelsPerMillimeter => BasePixelsPerMillimeter * (_zoomPercent / 100);

    /// <summary>设置缩放百分比，超出范围时自动限制到有效区间。</summary>
    public void SetZoom(double zoomPercent)
    {
        double normalized = Math.Clamp(zoomPercent, 25, 400);
        if (Math.Abs(normalized - _zoomPercent) < .01) return;
        _zoomPercent = normalized;
        Changed?.Invoke();
    }

    /// <summary>根据可用视口和页面尺寸计算适合页宽的缩放比例。</summary>
    public void FitPageWidth(double viewportWidth, double pageWidth)
    {
        SetZoom(CalculateFitZoom(viewportWidth, pageWidth));
    }

    /// <summary>根据可用视口和页面尺寸计算完整页面可见的缩放比例。</summary>
    public void FitWholePage(double viewportWidth, double viewportHeight, double pageWidth, double pageHeight)
    {
        SetZoom(Math.Min(CalculateFitZoom(viewportWidth, pageWidth), CalculateFitZoom(viewportHeight, pageHeight)));
    }

    private static double CalculateFitZoom(double viewportLength, double pageLength)
    {
        if (viewportLength <= 0 || pageLength <= 0) return 100;
        // 预留 48px 给滚动区内边距和标尺，避免计算结果恰好触发滚动条。
        return ((Math.Max(1, viewportLength - 48) / (pageLength * BasePixelsPerMillimeter)) * 100);
    }
    /// <summary>按指定增量调整当前缩放百分比。</summary>
    public void ZoomBy(double deltaPercent) => SetZoom(_zoomPercent + deltaPercent);

    /// <summary>将毫米转换为当前缩放比例下的屏幕像素。</summary>
    public double ToPixels(double millimeters) => millimeters * PixelsPerMillimeter;

    /// <summary>将屏幕像素转换为当前缩放比例下的毫米。</summary>
    public double ToMillimeters(double pixels) => pixels / PixelsPerMillimeter;
}
