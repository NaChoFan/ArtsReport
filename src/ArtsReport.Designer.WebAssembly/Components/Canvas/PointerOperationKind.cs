namespace ArtsReport.Designer.WebAssembly.Components.Canvas;

/// <summary>表示画布中对现有组件的指针操作。</summary>
internal enum PointerOperationKind
{
    /// <summary>平移选区。</summary>
    Move,

    /// <summary>通过控制点缩放组件。</summary>
    Resize,
}
