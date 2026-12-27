using System.Text.Json;
using System.Text.Json.Serialization;
using ArtsReport.Export.Pdf;

namespace ArtsReport.Server;

/// <summary>
/// 表示宿主无关的报表渲染请求；保留历史Server名称，供Web与Native共用。
/// </summary>
public sealed class ServerReportRenderRequest
{
    /// <summary>
    /// 获取或设置模板文件路径。与 <see cref="TemplateContent"/> 二选一。
    /// </summary>
    public string? TemplatePath { get; set; }

    /// <summary>
    /// 获取或设置模板文本内容。与 <see cref="TemplatePath"/> 二选一。
    /// </summary>
    public string? TemplateContent { get; set; }

    /// <summary>
    /// 获取或设置模板文件名，用于识别 JSON 或 XML 格式。
    /// </summary>
    public string? TemplateFileName { get; set; }

    /// <summary>
    /// 获取或设置运行时 JSON 数据。为空时使用模板内数据源配置。
    /// </summary>
    public string? DataJson { get; set; }

    /// <summary>
    /// 获取或设置运行时 JSON 数据要覆盖的数据源名称。为空时自动选择唯一数据源。
    /// </summary>
    public string? DataSourceName { get; set; }

    /// <summary>
    /// 获取或设置本次请求的全部命名行集，各值为 JSON 对象数组。空表传 []，无数据源的报表传 {}。
    /// 非空时必须使用模板正文，并覆盖每个启用源，禁止同时指定单源字段、文件路径或回退到模板连接。
    /// 保持 null 时沿用原单源协议。
    /// </summary>
    [JsonConverter(typeof(ReportRowSetsJsonConverter))]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, JsonElement>? DataSources { get; set; }

    /// <summary>
    /// 获取或设置运行时报表参数。
    /// </summary>
    public Dictionary<string, string?> Parameters { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>获取或设置本次 PDF 导出的归档、DPI、图片质量和 Producer 选项；非 PDF 请求忽略。</summary>
    public PdfExportOptions? PdfOptions { get; set; }

    /// <summary>获取或设置本次 XLSX 是否缩放到一张打印纸；默认保持100%尺寸，不授予公式执行权限。</summary>
    public bool XlsxFitToPage { get; set; }
    /// <summary>获取或设置是否显式选择XLSX留白快照叠加；原单元格值保留，编辑值不会自动刷新显示文本，不授予公式权限。</summary>
    public bool XlsxCellPaddingOverlay { get; set; }
    /// <summary>获取或设置本次RTF是否导出为可编辑富文本框以保留字符底色；不产生对应原生单元格值，不授予公式权限。</summary>
    public bool XlsxRichTextAsDrawing { get; set; }
    /// <summary>获取或设置本次FRX导入是否恢复未指定单格的原生默认留白；可能改变排版，默认false保持旧导入行为。</summary>
    public bool RestoreNativeCellPadding { get; set; }
}
