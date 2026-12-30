namespace ArtsReport.Export.Common;

/// <summary>使用作用域保证局部裁剪或变换在返回及异常时均恢复。</summary>
internal readonly ref struct DrawingState
{
    private readonly DrawingCanvas _canvas;

    /// <summary>保存当前状态。</summary>
    internal DrawingState(DrawingCanvas canvas)
    {
        _canvas = canvas;
        canvas.Save();
    }

    /// <summary>恢复进入作用域前的状态。</summary>
    public void Dispose() => _canvas.Restore();
}
