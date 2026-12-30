using ArtsReport.Layout;
using Microsoft.JSInterop;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>只替换当轮布局快照中的位图，不修改设计器的源图或临时数据。重复图片在本次排版内只转换一次。</summary>
    private async Task PrepareColorKeysAsync(ReportLayoutDocument document)
    {
        Dictionary<(string Source, string Key), string?> cache = [];
        var remaining = new Stack<LayoutComponent>(document.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components));
        while (remaining.TryPop(out var component))
        {
            foreach (var child in component.GetChildren()) remaining.Push(child);
            if (component.Content is not PictureLayoutContent { TransparentColor: { Length: > 0 } color } picture ||
                !picture.Source.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)) continue;
            var key = (picture.Source, color);
            if (!cache.TryGetValue(key, out var converted))
            {
                converted = await _browserRuntime!.InvokeAsync<string?>("artsReportDesigner.previewColorKey", picture.Source, color);
                cache.Add(key, converted);
            }
            if (converted is null) continue;
            picture.Source = converted;
            picture.TransparentColor = null;
        }
    }
}
