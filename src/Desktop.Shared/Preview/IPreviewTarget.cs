using ArtsReport.Layout;

namespace ArtsReport.Desktop.Shared.Preview;

/// <summary>由宿主实现的预览布局替换入口，调度器不持有窗口的所有权。</summary>
internal interface IPreviewTarget
{
    /// <summary>在所属界面线程提交一份已准备完成的布局。</summary>
    /// <param name="layout">本次准备的整单页面。</param>
    /// <param name="token">取消当前替换，不修改其他窗口。</param>
    /// <returns>界面完成更新或发生错误时结束的任务。</returns>
    Task ReplaceAsync(ReportLayoutDocument layout, CancellationToken token);
}
