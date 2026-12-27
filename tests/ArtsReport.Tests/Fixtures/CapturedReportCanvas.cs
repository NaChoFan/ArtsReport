using ArtsReport.Designer.WebAssembly.Components;
using Microsoft.AspNetCore.Components;

namespace ArtsReport.Tests.Fixtures;

/// <summary>保留生产画布的渲染实现，捕获组件实例以调用浏览器公开回调。</summary>
internal sealed class CapturedReportCanvas : ReportCanvas
{
    /// <summary>返回本次渲染创建的组件实例。</summary>
    [Parameter] public Action<CapturedReportCanvas>? Capture { get; set; }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        base.OnInitialized();
        Capture?.Invoke(this);
    }
}
