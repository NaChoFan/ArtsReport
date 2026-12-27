using ArtsReport.Layout;
using ArtsReport.Rendering;
using static ArtsReport.Export.Excel.OpenDocument.OdsNamespaces;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>保存相对原图物理尺寸的四边裁剪量，顺序遵循ODF的top/right/bottom/left。</summary>
/// <param name="Top">原图顶部裁掉的毫米。</param>
/// <param name="Right">原图右侧裁掉的毫米。</param>
/// <param name="Bottom">原图底部裁掉的毫米。</param>
/// <param name="Left">原图左侧裁掉的毫米。</param>
internal sealed record OdsImageClip(double Top, double Right, double Bottom, double Left)
{
    /// <summary>获取严格使用逗号及物理单位的ODF clipShape，保持工作簿数值不随区域变化。</summary>
    internal string Shape => $"rect({N(Top)}mm, {N(Right)}mm, {N(Bottom)}mm, {N(Left)}mm)";

    /// <summary>将可见框与完整目标矩形的差值逐轴映射回原图毫米；无裁剪时不要求密度。</summary>
    /// <param name="image">经过验证且原字节保留的资源。</param>
    /// <param name="full">按缩放/对齐计算的整图目标区域。</param>
    /// <param name="visible">整图与组件内容区的交集。</param>
    /// <returns>原生裁剪量；完整可见时为null。</returns>
    /// <exception cref="ReportRenderingException">需要裁剪却缺少可靠物理密度，或长度不能安全表达。</exception>
    internal static OdsImageClip? Create(OdsImageResource image, LayoutRectangle full, LayoutRectangle visible)
    {
        double left = Math.Max(0, visible.Left - full.Left), top = Math.Max(0, visible.Top - full.Top);
        double right = Math.Max(0, full.Right - visible.Right), bottom = Math.Max(0, full.Bottom - visible.Bottom);
        if (left == 0 && top == 0 && right == 0 && bottom == 0) return null;
        OdsImagePhysicalSize size = image.PhysicalSize ?? throw new ReportRenderingException("ODS图片需要裁剪但原图物理分辨率缺失、无绝对单位或含未处理/冲突元数据，不能假定96dpi。");
        OdsImageClip clip = new(top / full.Height * size.Height, right / full.Width * size.Width,
            bottom / full.Height * size.Height, left / full.Width * size.Width);
        // 已核对Calc导入会忽略超过4000mm的单边裁剪；拒绝而非生成RNG通过但消费时变形的属性。
        double[] values = [clip.Top, clip.Right, clip.Bottom, clip.Left];
        if (values.Any(value => !double.IsFinite(value) || value > 4000 || value > 0 && value < .000001)
            || Math.Round(clip.Left, 6) + Math.Round(clip.Right, 6) >= size.Width
            || Math.Round(clip.Top, 6) + Math.Round(clip.Bottom, 6) >= size.Height)
            throw new ReportRenderingException("ODS图片原图裁剪量超出安全范围或低于当前毫米精度。");
        return clip;
    }
}
