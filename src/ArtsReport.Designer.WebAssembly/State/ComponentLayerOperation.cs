namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>定义设计器组件图层调整方式。</summary>
public enum ComponentLayerOperation
{
    /// <summary>置于最顶层。</summary>
    BringToFront,
    /// <summary>置于最底层。</summary>
    SendToBack,
    /// <summary>上移一层。</summary>
    BringForward,
    /// <summary>下移一层。</summary>
    SendBackward,
}
