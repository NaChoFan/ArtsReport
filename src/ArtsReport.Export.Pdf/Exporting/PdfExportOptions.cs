namespace ArtsReport.Export.Pdf;

/// <summary>
/// 定义加密 PDF 文档允许的用户权限标志，对应 ISO 32000-1 标准安全处理程序权限位。
/// </summary>
[Flags]
public enum PdfPermissions
{
    /// <summary>禁止所有可选用户操作。</summary>
    None = 0,

    /// <summary>允许打印文档。</summary>
    AllowPrint = 1 << 0,

    /// <summary>允许修改文档内容。</summary>
    AllowModify = 1 << 1,

    /// <summary>允许复制或提取文本和图像。</summary>
    AllowCopy = 1 << 2,

    /// <summary>允许添加或修改批注及填写表单。</summary>
    AllowAnnotations = 1 << 3,

    /// <summary>允许全部标准权限。</summary>
    All = AllowPrint | AllowModify | AllowCopy | AllowAnnotations,
}

/// <summary>配置 PDF 文档级高保真与归档输出选项。</summary>
public sealed class PdfExportOptions
{
    /// <summary>获取或设置是否按本次文档字形生成嵌入字体子集；默认开启，不支持或无子集API时保留原字体。</summary>
    public bool SubsetFonts { get; set; } = true;

    /// <summary>旧版 PDF 在页脚将延伸到底的水平直线连接至运行时外框右下角。默认关闭，普通导出保持与预览相同的轴向。</summary>
    public bool UseLegacyPageFooterLineBounds { get; set; }
    /// <summary>获取或设置是否生成带 XMP、sRGB 输出意图和文档标识的 PDF/A-2b。</summary>
    public bool PdfA { get; set; }

    /// <summary>获取或设置 PDF 不支持的绘制效果栅格化时使用的 DPI，允许 72-1200。</summary>
    public float RasterDpi { get; set; } = 300;

    /// <summary>获取或设置不透明图片编码质量；0-100 使用 JPEG，101 表示无损。</summary>
    public int EncodingQuality { get; set; } = 101;

    /// <summary>获取或设置写入 PDF Producer 字段的导出程序名称。</summary>
    public string Producer { get; set; } = "ArtsReport";

    /// <summary>获取或设置可选的文档创建时间；为空时避免人为注入不稳定时间。</summary>
    public DateTime? Creation { get; set; }

    /// <summary>获取或设置可选的文档最后修改时间。</summary>
    public DateTime? Modified { get; set; }

    /// <summary>获取或设置打开 PDF 所需的用户密码；为空时无打开密码。</summary>
    public string? UserPassword { get; set; }

    /// <summary>获取或设置控制 PDF 权限的所有者密码；与 UserPassword 均为空时不加密。</summary>
    public string? OwnerPassword { get; set; }

    /// <summary>获取或设置加密 PDF 的用户权限掩码；默认允许全部权限。</summary>
    public PdfPermissions Permissions { get; set; } = PdfPermissions.All;

    /// <summary>获取或设置是否将布局大纲树写入原生 PDF 书签目录（/Outlines）；默认开启。</summary>
    public bool IncludeOutlines { get; set; } = true;

    /// <summary>可选的进程内签名配置。不从服务请求 JSON 读取，也不会序列化签名回调。不能与密码加密或 PDF/A 组合。</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public PdfSignatureOptions? Signature { get; set; }

    /// <summary>进程内宿主声明的交互域，不接受服务请求 JSON 注入。默认空集合，不改变原始文档。</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<PdfFormField> FormFields { get; set; } = [];

    /// <summary>为当前文档合并模板签名域，避免修改可能被多个请求复用的导出选项。</summary>
    /// <param name="fields">当前文档实际输出的全部表单域。</param>
    /// <returns>独立的请求选项，保留其他设置。</returns>
    internal PdfExportOptions WithFormFields(IReadOnlyList<PdfFormField> fields)
    {
        var copy = (PdfExportOptions)MemberwiseClone();
        copy.FormFields = fields;
        return copy;
    }
}
