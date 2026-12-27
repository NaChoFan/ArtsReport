namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>协调画布指针预览与工作区的几何变更通知。</summary>
public sealed partial class DesignerState
{
    private bool _previewingPointerGeometry;
    private bool _pendingPointerGeometry;

    /// <summary>只在当前同步预览期间推迟几何通知，避免跨过异步边界吞掉撤销、切页等操作。</summary>
    /// <param name="preview">由画布负责局部重绘的几何编辑。</param>
    internal void PreviewPointerGeometry(Action preview)
    {
        bool previous = _previewingPointerGeometry;
        _previewingPointerGeometry = true;
        try
        {
            preview();
        }
        finally
        {
            _previewingPointerGeometry = previous;
        }
    }

    /// <summary>画布预览在松手后统一通知属性栏等订阅者，键盘和其它入口仍即时通知。</summary>
    private void NotifyGeometryChanged()
    {
        if (_previewingPointerGeometry) _pendingPointerGeometry = true;
        else NotifyChanged();
    }

    /// <summary>指针操作结束或画布销毁时补发尚未同步到工作区的几何变更。</summary>
    /// <returns>本次已触发工作区重绘时返回真。</returns>
    internal bool FlushPointerGeometry()
    {
        if (!_pendingPointerGeometry) return false;
        NotifyChanged();
        return true;
    }
}
