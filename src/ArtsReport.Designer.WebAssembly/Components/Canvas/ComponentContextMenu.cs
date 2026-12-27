using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.Components.Canvas;

/// <summary>保存组件右键菜单的目标与浏览器视口位置。</summary>
/// <param name="Component">当前操作的组件。</param>
/// <param name="ClientX">相对视口的横坐标，单位为像素。</param>
/// <param name="ClientY">相对视口的纵坐标，单位为像素。</param>
internal sealed record ComponentContextMenu(ReportComponent Component, double ClientX, double ClientY);
