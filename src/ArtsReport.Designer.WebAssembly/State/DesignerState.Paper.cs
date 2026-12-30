using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    // 预设只用于设计器选纸，以纵向毫米尺寸登记。模板仍以实际宽高为准。
    private static readonly (string Name, double Width, double Height)[] PaperSizes =
    [
        ("A3", 297, 420),
        ("A4", 210, 297),
        ("A5", 148, 210),
        ("A6", 105, 148),
        ("B4 (ISO)", 250, 353),
        ("B5 (ISO)", 176, 250),
        ("Letter", 215.9, 279.4),
        ("Legal", 215.9, 355.6),
    ];

    /// <summary>按当前纸张方向列出各规格应用后实际写入的毫米宽高。</summary>
    /// <param name="orientation">页面当前的横向或纵向设置。</param>
    /// <returns>每个选项的名称及对应方向的宽度、高度。</returns>
    internal static IEnumerable<(string Name, double Width, double Height)> GetPaperSizes(PageOrientation orientation)
    {
        foreach (var size in PaperSizes)
        {
            yield return orientation == PageOrientation.Landscape ? (size.Name, size.Height, size.Width) : size;
        }
    }

    /// <summary>从长短边识别纸型，容许模板换算尾差。切页、手输和撤销均直接读取当前尺寸。</summary>
    /// <param name="settings">待识别的页面设置，识别过程不修改原始宽高或方向。</param>
    /// <returns>匹配的纸型名称，非标准尺寸返回空字符串以显示自定义。</returns>
    internal static string GetPaperSizeName(PageSettings settings)
    {
        double shortSide = Math.Min(settings.Width, settings.Height);
        double longSide = Math.Max(settings.Width, settings.Height);
        return PaperSizes.FirstOrDefault(size =>
            Math.Abs(size.Width - shortSide) < 0.01 && Math.Abs(size.Height - longSide) < 0.01).Name ?? string.Empty;
    }

    /// <summary>将纸张预设应用到当前页，保留方向、页边距、分栏及已有内容。</summary>
    /// <param name="page">触发选纸的页面，切换页面后忽略旧事件。</param>
    /// <param name="name">选项中的纸型名称，未识别的名称不产生修改。</param>
    internal void SetPaperSize(ReportPage page, string? name)
    {
        var orientation = page.Settings.Orientation;
        var size = GetPaperSizes(orientation).FirstOrDefault(item => item.Name == name);
        if (size.Name is not null) ApplyPaper(page, size.Width, size.Height, orientation);
    }

    /// <summary>切换方向时按长短边放置纸张，兼容自定义尺寸和方向标记与实际宽高不一致的旧模板。</summary>
    /// <param name="page">触发方向选择的页面。</param>
    /// <param name="orientation">切换后的目标方向。</param>
    internal void SetPageOrientation(ReportPage page, PageOrientation orientation)
    {
        if (!Enum.IsDefined(orientation)) return;
        double width = page.Settings.Width, height = page.Settings.Height;
        if ((width > height) != (orientation == PageOrientation.Landscape)) (width, height) = (height, width);
        ApplyPaper(page, width, height, orientation);
    }

    /// <summary>将纸张几何和方向作为一次编辑提交，防止撤销后只恢复其中一条边。</summary>
    /// <param name="page">仍须处于选中状态的页面。</param>
    /// <param name="width">实际宽度，单位为毫米。</param>
    /// <param name="height">实际高度，单位为毫米。</param>
    /// <param name="orientation">与宽高一起保存的纸张方向。</param>
    private void ApplyPaper(ReportPage page, double width, double height, PageOrientation orientation)
    {
        if (IsBusy || SelectedPage != page) return;
        var settings = page.Settings;
        if (settings.Width == width && settings.Height == height && settings.Orientation == orientation) return;

        CaptureEditSnapshot();
        settings.Width = width;
        settings.Height = height;
        settings.Orientation = orientation;
        MarkChanged();
    }
}
