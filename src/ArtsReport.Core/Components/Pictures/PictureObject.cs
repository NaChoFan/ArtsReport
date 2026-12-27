namespace ArtsReport.Core;

/// <summary>
/// 表示报表中的图片组件，可通过路径、链接、资源名或数据字段加载图片。
/// </summary>
public sealed class PictureObject : ReportComponent
{
    private PicturePadding _padding = new();
    private double _maxWidth;
    private double _maxHeight;
    /// <summary>
    /// 获取或设置图片来源。
    /// </summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>
    /// 获取或设置图片来源类型。
    /// </summary>
    public PictureSourceKind SourceKind { get; set; } = PictureSourceKind.Path;

    /// <summary>
    /// 获取或设置运行时图片来源表达式。非空时优先于固定来源和数据字段，可返回路径、URL、Data URL、Base64 或字节数组。
    /// </summary>
    public string ImageSourceExpression { get; set; } = string.Empty;

    /// <summary>
    /// 获取或设置图片缩放方式。
    /// </summary>
    public PictureSizeMode SizeMode { get; set; } = PictureSizeMode.Contain;

    /// <summary>
    /// 获取或设置图片在内容区域中的九宫格对齐位置。
    /// </summary>
    public PictureImageAlign ImageAlign { get; set; }

    /// <summary>
    /// 获取或设置图片内容的裁剪形状。
    /// </summary>
    public PictureShape Shape { get; set; }

    /// <summary>
    /// 获取或设置运行时最大宽度，单位为毫米；0 表示不限制。
    /// </summary>
    public double MaxWidth
    {
        get => _maxWidth;
        set
        {
            _maxWidth = double.IsFinite(value) ? Math.Max(0, value) : 0;
            if (_maxWidth > 0 && Width > _maxWidth) Width = _maxWidth;
        }
    }

    /// <summary>
    /// 获取或设置运行时最大高度，单位为毫米；0 表示不限制。
    /// </summary>
    public double MaxHeight
    {
        get => _maxHeight;
        set
        {
            _maxHeight = double.IsFinite(value) ? Math.Max(0, value) : 0;
            if (_maxHeight > 0 && Height > _maxHeight) Height = _maxHeight;
        }
    }

    /// <inheritdoc />
    public override double Width
    {
        get => base.Width;
        set => base.Width = MaxWidth > 0 ? Math.Min(value, MaxWidth) : value;
    }

    /// <inheritdoc />
    public override double Height
    {
        get => base.Height;
        set => base.Height = MaxHeight > 0 ? Math.Min(value, MaxHeight) : value;
    }

    /// <summary>
    /// 获取或设置运行时加载失败时是否输出错误占位图；设计器始终保留可选中的诊断占位。
    /// </summary>
    public bool ShowErrorImage { get; set; }

    /// <summary>
    /// 获取或设置需要精确替换为全透明的 RGB 色键；为空表示不启用。
    /// </summary>
    public string? TransparentColor { get; set; }

    /// <summary>
    /// 获取或设置顺时针旋转角度。布局阶段会把任意整数规范到 0-359 度。
    /// </summary>
    public int Angle { get; set; }

    /// <summary>
    /// 获取或设置是否以灰度方式输出图片。
    /// </summary>
    public bool Grayscale { get; set; }

    /// <summary>
    /// 获取或设置图片透明度，0 表示不透明，1 表示完全透明。
    /// </summary>
    public double Transparency { get; set; }

    /// <summary>
    /// 获取或设置是否平铺图片。启用后忽略普通缩放模式，以图片原始尺寸重复填充内容区。
    /// </summary>
    public bool Tile { get; set; }

    /// <summary>
    /// 获取或设置图片内容与组件边界之间的内边距，单位为毫米。
    /// </summary>
    public PicturePadding Padding
    {
        get => _padding;
        set => _padding = value ?? new PicturePadding();
    }
}

/// <summary>
/// 表示图片组件四个方向的内边距，单位为毫米。
/// </summary>
public sealed class PicturePadding : ReportPadding { }
