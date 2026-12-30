namespace ArtsReport.Core;

/// <summary>
/// 定义 QR Code 二维码的纠错等级。
/// </summary>
public enum QrErrorCorrectionLevel
{
    /// <summary>L 级（约 7% 纠错能力，默认，兼容既有模板）。</summary>
    Low = 0,

    /// <summary>M 级（约 15% 纠错能力）。</summary>
    Medium = 1,

    /// <summary>Q 级（约 25% 纠错能力）。</summary>
    Quartile = 2,

    /// <summary>H 级（约 30% 纠错能力）。</summary>
    High = 3,
}

/// <summary>
/// 表示报表中的条码组件，保存条码值、表达式和编码类型。
/// </summary>
public sealed class BarcodeObject : ReportComponent
{
    /// <summary>条码连同说明的顺时针旋转角度，单位为度。</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int Angle { get; set; }

    /// <summary>按所选商品码的有效位数取数字正文并重算末位校验码。默认关闭，普通模板仍严格验证输入号码。</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool RecalculateCheckDigit { get; set; }

    /// <summary>允许旧宿主的扩展单轨码超过十六条。只用于复现非标准样张，正式药品码默认仍限制至 131070。</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ExtendedPharmacode { get; set; }

    private double _code39WideBarRatio = 3;
    private double? _qrAutoZoom;
    /// <summary>
    /// 获取或设置条码显示值。
    /// </summary>
    public string Value { get; set; } = "1234567890";

    /// <summary>
    /// 获取或设置条码表达式。为空时使用 <see cref="Value"/>。
    /// </summary>
    public string? Expression { get; set; }

    /// <summary>
    /// 获取或设置条码类型。
    /// </summary>
    public BarcodeKind Kind { get; set; } = BarcodeKind.Code128;

    /// <summary>
    /// 获取或设置是否显示条码下方文本。
    /// </summary>
    public bool ShowText { get; set; } = true;

    /// <summary>
    /// 获取或设置Code39是否添加Mod-43校验字符；不改变显示值。默认false保留旧模板行为，其他编码忽略但保留该设置。
    /// </summary>
    public bool Code39CalculateChecksum { get; set; }

    /// <summary>获取或设置Code39编码时是否去掉首尾空白；默认true保留旧行为，false允许将首尾ASCII空格作为数据编码。显示值不改。</summary>
    public bool Code39Trim { get; set; } = true;

    /// <summary>获取或设置Code39宽条/窄条比值，须为2至3的有限数；默认3保留旧模板，其他编码仅保留偏好。</summary>
    public double Code39WideBarRatio
    {
        get => _code39WideBarRatio;
        set
        {
            if (!double.IsFinite(value) || value is < 2 or > 3) throw new ArgumentOutOfRangeException(nameof(value), "Code39宽窄比必须为2至3的有限数。");
            _code39WideBarRatio = value;
        }
    }

    /// <summary>获取或设置 QR Code 的纠错等级；默认 Low 保持旧模板兼容，其他编码保留该设置。</summary>
    public QrErrorCorrectionLevel QrErrorCorrection { get; set; } = QrErrorCorrectionLevel.Low;

    /// <summary>获取或设置 QR 自动尺寸的缩放倍数。每模块基准宽度为 4 个 96 DPI 像素，空值沿用设计框尺寸。</summary>
    public double? QrAutoZoom
    {
        get => _qrAutoZoom;
        set
        {
            if (value is double zoom && (!float.IsFinite((float)zoom) || (float)zoom <= 0))
                throw new ArgumentOutOfRangeException(nameof(value), "QR 自动缩放倍数须为单精度范围内的正有限数。");
            _qrAutoZoom = value;
        }
    }

    /// <summary>获取或设置 QR 自动尺寸时是否在四周各预留四个模块的静区。固定设计框不受该属性影响。</summary>
    public bool QrQuietZone { get; set; } = true;

    /// <summary>获取或设置 Data Matrix 与 GS1 DataMatrix 的符号行列数，默认按内容自动选择方形。</summary>
    public DataMatrixSymbolSize DataMatrixSize { get; set; }

    /// <summary>获取或设置标准 PDF417 的数据列数，零为自动，固定值为 1 至 30。</summary>
    public int Pdf417Columns { get; set; }

    /// <summary>获取或设置标准 PDF417 的行数，零为自动，固定值为 3 至 90。</summary>
    public int Pdf417Rows { get; set; }

    /// <summary>获取或设置标准 PDF417 的纠错级别，0 至 8 对应 2 至 512 个纠错码字，默认 2。</summary>
    public int Pdf417ErrorCorrection { get; set; } = 2;
}
