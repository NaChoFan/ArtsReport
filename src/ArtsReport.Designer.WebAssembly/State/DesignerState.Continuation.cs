using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>当前预览及其导出使用的断打位置。关闭预览、修改设计或切换数据后失效，不写入报表及撤销快照。</summary>
    internal PrintContinuation? Continuation { get; private set; }

    /// <summary>切换本轮纸面起印设置。切换模式或定位参数时清除旧输出，同时保留宿主授权的预览数据。</summary>
    /// <param name="continuation">已印行数和首张定位。空引用恢复整份报表的普通预览和导出。</param>
    /// <exception cref="ArgumentOutOfRangeException">参数范围不合法时不更改当前预览。</exception>
    internal void SetContinuation(PrintContinuation? continuation)
    {
        if (Continuation == continuation) return;
        continuation?.GetStartMillimeters();
        InvalidateGeneratedFiles();
        Continuation = continuation;
        NotifyChanged();
    }
}
