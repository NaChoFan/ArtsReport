namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>定义画布使用方向键选择相邻组件时的空间方向。</summary>
public enum ComponentNavigationDirection
{
    /// <summary>选择左侧最近组件。</summary>
    Left,
    /// <summary>选择右侧最近组件。</summary>
    Right,
    /// <summary>选择上方最近组件。</summary>
    Up,
    /// <summary>选择下方最近组件。</summary>
    Down,
}
