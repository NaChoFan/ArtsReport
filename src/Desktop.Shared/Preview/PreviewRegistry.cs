using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ArtsReport.Layout;

namespace ArtsReport.Desktop.Shared.Preview;

/// <summary>跟踪报表对应的预览窗口，在窗口所属的界面线程上调度布局刷新。</summary>
internal sealed class PreviewRegistry
{
    private readonly object _gate = new();
    private readonly Dictionary<Integration.Report, List<PreviewRegistration>> _windows = [];

    /// <summary>登记一个预览窗口，返回用于在窗口关闭时注销的凭据。</summary>
    internal IDisposable Register(Integration.Report report, IPreviewTarget target, SynchronizationContext dispatcher)
    {
        PreviewRegistration registration = new(this, report, target, dispatcher);
        lock (_gate)
        {
            if (!_windows.TryGetValue(report, out var windows)) _windows[report] = windows = [];
            windows.Add(registration);
        }
        return registration;
    }

    /// <summary>对同一报表的所有活动窗口提交布局，并等待已开始的更新结束。</summary>
    internal Task RefreshAsync(Integration.Report report, ReportLayoutDocument layout, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        PreviewRegistration[] targets;
        lock (_gate) targets = _windows.TryGetValue(report, out var windows) ? windows.ToArray() : [];
        return Task.WhenAll(targets.Select(window => DispatchAsync(window, layout, token)));
    }

    /// <summary>登记单个刷新任务并在完成后移除，窗口注销时可以撤销排队的任务。</summary>
    private async Task DispatchAsync(PreviewRegistration registration, ReportLayoutDocument layout, CancellationToken token)
    {
        PreviewDispatchJob job = new(registration, layout, token);
        lock (_gate)
        {
            if (!registration.Active) return;
            registration.Jobs.Add(job);
        }
        try
        {
            using var cancellation = token.Register(job.CancelQueued);
            job.Post();
            await job.Completion.ConfigureAwait(false);
        }
        finally { lock (_gate) registration.Jobs.Remove(job); }
    }

    /// <summary>注销窗口并撤销尚未开始的刷新，已进入界面线程的更新由窗口自行收尾。</summary>
    /// <param name="registration">需要从注册表移除的窗口实例。</param>
    internal void Remove(PreviewRegistration registration)
    {
        PreviewDispatchJob[] jobs;
        lock (_gate)
        {
            if (!registration.Active) return;
            registration.Active = false;
            var windows = _windows[registration.Report];
            windows.Remove(registration);
            if (windows.Count == 0) _windows.Remove(registration.Report);
            jobs = registration.Jobs.ToArray();
        }
        // 不在注册锁中完成Task，UI关闭/取消回调不能重入该锁。
        foreach (var job in jobs) job.SkipQueued();
    }
}
