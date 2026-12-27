namespace ArtsReport.Serialization;

/// <summary>
/// 表示报表模板加载选项。
/// </summary>
public sealed class ReportLoadOptions
{
    /// <summary>兼容旧 Web 模板中省略的单元格无框和二维码示例文本。显式声明及数据绑定优先。</summary>
    public bool RestoreNativeWebDefaults { get; set; }
    /// <summary>显式将原生FRX业务对象层级迁移为产品平面源、生成身份关系及当前/祖先字段表达式；默认false。迁移后保存的是产品模型，不保证恢复原生嵌套XML；不支持的脚本/歧义/跨行引用必须拒绝，不是放宽严格检查。</summary>
    public bool ConvertBusinessObjectHierarchy { get; set; }
    /// <summary>字符串入口解码/单成员Gzip解压后的最大模板字节数，默认64MiB，须为正；不改变外部流/文件入口已有契约。</summary>
    public int MaximumStringTemplateBytes { get; set; } = 64 * 1024 * 1024;
    /// <summary>
    /// 获取或设置期望的模板格式。
    /// </summary>
    public TemplateFormat Format { get; set; } = TemplateFormat.Auto;

    /// <summary>获取模板服务最近一次成功读取时实际使用的格式。自动识别的结果独立于调用方指定的 Format。</summary>
    public TemplateFormat LoadedFormat { get; internal set; } = TemplateFormat.Auto;

    /// <summary>
    /// 获取或设置是否允许加载模板中的脚本内容。
    /// </summary>
    public bool AllowScripts { get; set; }
    /// <summary>获取或设置FRX未指定单格Padding时是否恢复原生2,1,2,1默认值；默认false保留既有导入几何。产品明确的旧留白标记优先，JSON/XML不受影响。</summary>
    public bool RestoreNativeCellPadding { get; set; }

    /// <summary>获取或设置无新拆分标记的旧产品FRX是否把CanBreak解释为合并格开关；默认false遵守原生纵向分页语义。有旧ArtsReport.HorizontalPagination标记时自动迁移，新ArtsReport.SplitRowSpans标记优先。</summary>
    public bool UseLegacyTableCanBreak { get; set; }

    /// <summary>获取本次导入诊断的接收集合；复用选项时由调用方清理，不写入报表模板。</summary>
    public IList<ReportImportDiagnostic> Diagnostics { get; } = new List<ReportImportDiagnostic>();

    /// <summary>获取或设置是否拒绝已检测到的有损导入；不代表对所有未知属性均有覆盖。</summary>
    public bool RejectUnsupportedContent { get; set; }
}
