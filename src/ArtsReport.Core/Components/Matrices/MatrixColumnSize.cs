namespace ArtsReport.Core;

/// <summary>表示Matrix一种动态列角色的手工毫米尺寸，独立于模板占位总宽。</summary>
public sealed class MatrixColumnSize
{
    /// <summary>获取或设置本角色的内容自动宽度覆盖；null继承Matrix.AutoSize，false保持手工宽度，true按内容调整。</summary>
    public bool? AutoSize { get; set; }
    /// <summary>获取或设置设计列宽，单位毫米；零使用模板总宽均分基线。</summary>
    public double Width { get; set; }
    /// <summary>获取或设置最小毫米宽度，零不限。</summary>
    public double MinWidth { get; set; }
    /// <summary>获取或设置最大毫米宽度，零不限；不能小于有效最小宽度。</summary>
    public double MaxWidth { get; set; }
}
