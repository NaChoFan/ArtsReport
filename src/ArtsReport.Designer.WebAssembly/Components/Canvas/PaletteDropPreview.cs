using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.Components.Canvas;

/// <summary>记录工具箱组件即将放置的报表带和带内坐标。</summary>
/// <param name="Band">操作所在的报表带。</param>
/// <param name="Left">相对左边界的横坐标，单位为毫米。</param>
/// <param name="Top">相对上边界的纵坐标，单位为毫米。</param>
internal sealed record PaletteDropPreview(ReportBand Band, double Left, double Top);
