using ArtsReport.Core;
using ArtsReport.Scripting;

namespace ArtsReport.Integration;

public partial class Report
{
    // 只限制标准Report桥接的有效期，不是沙箱：可信代码仍可保留Document/业务对象引用并直接操作。
    private sealed class ActiveScriptHost(Report owner, CancellationToken cancellationToken, ReportParameterBag? parameters = null) : IReportScriptHost
    {
        private bool _active = true;
        private Task? _completion;
        /// <inheritdoc />
        public ReportDocument Document { get { CheckScope(); return owner.Document; } }
        /// <inheritdoc />
        public bool IsRunning { get { CheckScope(); return owner.IsRunning; } }
        /// <inheritdoc />
        public bool Aborted { get { CheckScope(); return owner.Aborted; } }
        /// <inheritdoc />
        public bool NeedRefresh { get { CheckScope(); return owner.NeedRefresh; } set { CheckScope(); owner.NeedRefresh = value; } }
        /// <inheritdoc />
        public object? GetParameterValue(string name) { CheckScope(); return parameters is not null ? parameters.Get(name) : owner.GetParameterValue(name); }
        /// <inheritdoc />
        public object? GetVariableValue(string name) { CheckScope(); return parameters is not null ? parameters.Get(name) : owner.GetVariableValue(name); }
        /// <inheritdoc />
        public object? GetColumnValue(string name) { CheckScope(); return owner.GetColumnValue(name); }
        /// <inheritdoc />
        public object? GetColumnValueNullable(string name) { CheckScope(); return owner.GetColumnValueNullable(name); }
        /// <inheritdoc />
        public void SetParameterValue(string name, object? value) { CheckScope(); owner.SetParameterValue(name, value); parameters?.Set(name, value); }
        /// <inheritdoc />
        public object? FindObject(string name) { CheckScope(); return owner.FindObject(name); }
        /// <inheritdoc />
        public object? Calc(string expression) { CheckScope(); return owner.Calc(expression); }
        /// <inheritdoc />
        public object? InvokeMethod(string name, object?[]? arguments) { CheckScope(); return owner.InvokeMethod(name, arguments); }
        /// <inheritdoc />
        public void OnStartReport(EventArgs e) { CheckScope(); owner.OnStartReport(e); }
        /// <inheritdoc />
        public void OnFinishReport(EventArgs e) { CheckScope(); owner.OnFinishReport(e); }
        /// <inheritdoc />
        public void Abort() { CheckScope(); owner.Abort(); }
        internal void Invalidate() => Volatile.Write(ref _active, false);
        internal void KeepUntilCompleted(Task completion) => Volatile.Write(ref _completion, completion);

        private void CheckScope()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Volatile.Read(ref _active) || Volatile.Read(ref _completion)?.IsCompleted == true)
                throw new InvalidOperationException("本次报表脚本宿主上下文已结束。");
            owner.ThrowIfDisposed();
        }
    }
}
