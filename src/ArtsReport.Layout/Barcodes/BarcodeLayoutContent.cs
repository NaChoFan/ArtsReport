using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>
/// 表示条码组件布局内容，包含可渲染的模块序列和显示文本。
/// </summary>
public sealed class BarcodeLayoutContent
{
    /// <summary>包含条码及下方标注的整体旋转角度。</summary>
    public int Angle { get; set; }

    /// <summary>浏览器扩展编码器的临时 PNG，仅用于本次 HTML 预览和打印。</summary>
    [System.Text.Json.Serialization.JsonIgnore, System.Xml.Serialization.XmlIgnore]
    public string? EncodedImage { get; internal set; }

    /// <summary>
    /// 获取或设置条码类型。
    /// </summary>
    public BarcodeKind Kind { get; set; }

    /// <summary>
    /// 获取或设置条码值。
    /// </summary>
    public string Value { get; set; } = string.Empty;

    /// <summary>
    /// 获取或设置模块序列，true 表示黑色模块，false 表示空白模块。
    /// </summary>
    public List<bool> Modules { get; set; } = [];

    /// <summary>获取或设置一维模块的相对宽度；null表示每个模块等宽1，否则必须与Modules一一对应。二维不接受加权模块。</summary>
    public List<double>? ModuleWidths { get; set; }

    /// <summary>
    /// 获取或设置二维条码的模块列数，方形码即边长。零表示一维或未生成模块。
    /// </summary>
    public int MatrixSize { get; set; }

    /// <summary>获取按行存放的二维模块行数，包含 PDF417 展开后的行高。一维或无模块时返回零。</summary>
    public int MatrixRows => MatrixSize > 0 ? Modules.Count / MatrixSize : 0;

    /// <summary>
    /// 获取或设置是否显示条码文本。
    /// </summary>
    public bool ShowText { get; set; }

    /// <summary>
    /// 获取或设置渲染诊断信息。为空表示可以正常渲染。
    /// </summary>
    public string? DiagnosticMessage { get; set; }
}
