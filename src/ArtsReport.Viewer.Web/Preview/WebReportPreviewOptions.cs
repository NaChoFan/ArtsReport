using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Viewer.Web.Interactive;

namespace ArtsReport.Viewer.Web;

/// <summary>
/// 表示 Web 报表预览选项。
/// </summary>
public sealed class WebReportPreviewOptions
{
    /// <summary>获取或设置宿主字体测量策略，使预览自动尺寸与导出使用相同字体；为空保留既有估算，浏览器宿主不被强制依赖本地字体库。</summary>
    public IReportTextMeasurer? TextMeasurer { get; set; }

    /// <summary>
    /// 获取或设置报表运行上下文。
    /// </summary>
    public ReportExecutionContext ExecutionContext { get; set; } = new();

    /// <summary>
    /// 获取或设置表达式求值函数。
    /// </summary>
    public Func<string, ReportExecutionContext, object?>? EvaluateExpression { get; set; }

    /// <summary>
    /// 获取或设置是否启用商业级交互式查看器工具栏（分页、缩放、全文搜索、大纲目录树、打印与导出菜单）；
    /// 默认 false 保留纯静态 HTML 预览行为。
    /// </summary>
    public bool EnableInteractiveToolbar { get; set; }

    /// <summary>获取或设置交互模式下当报表存在大纲时是否显示左侧目录树；默认 true。</summary>
    public bool ShowOutlinePanel { get; set; } = true;

    /// <summary>获取或设置交互预览是否允许按组头折叠明细带。默认关闭，不改变分页、打印和导出的内容。</summary>
    public bool EnableGroupFolding { get; set; }

    /// <summary>获取或设置交互模式下是否显示全文搜索、区分大小写和全字匹配控件；默认 true。</summary>
    public bool ShowSearch { get; set; } = true;

    /// <summary>获取或设置交互模式下是否显示手动缩放、适宽和整页控件；默认 true。</summary>
    public bool ShowZoom { get; set; } = true;

    /// <summary>获取或设置交互模式下是否显示浏览器打印按钮；默认 true。</summary>
    public bool ShowPrintButton { get; set; } = true;

    /// <summary>
    /// 允许有主表记录的交互预览提交断打与恢复整单请求，默认关闭。仅当宿主能校验身份、防伪令牌，
    /// 并用同一份授权数据调用 <see cref="WebReportPreviewService.PreviewContinuationAsync"/> 时启用。
    /// </summary>
    public bool EnableContinuation { get; set; }

    /// <summary>
    /// 获取或设置交互模式下授权的导出菜单项（键为显示名称如 PDF/XLSX/ODS，值为整单下载或接口地址）。
    /// </summary>
    public Dictionary<string, string> ExportEndpoints { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 按 <see cref="ExportEndpoints"/> 已授权的格式名和当前断打布局签发下载地址。
    /// 宿主应按用户隔离保存该布局，下载时再次鉴权并仅导出该布局。未配置或返回空地址时隐藏该项，
    /// 断打期间永不使用整单地址。
    /// </summary>
    public Func<string, ReportLayoutDocument, string?>? CreateContinuationExportUrl { get; set; }

    /// <summary>
    /// 获取允许查看和编辑的参数完整名称，忽略大小写。默认空集合不输出表单。
    /// 启用交互工具栏且显式指定名称时，表单通过 POST 提交到当前预览页。
    /// 宿主应按请求创建选项、设置初始参数并验证提交权限。请勿列入密码等敏感字段。
    /// </summary>
    public ISet<string> EditableParameterNames { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 验证本次表单的全部可编辑字段并更新运行上下文。宿主完成身份与防伪验证后调用，
    /// 再将本选项传回 PreviewAsync 重新排版。转换失败不写入任何字段，不修改模板。
    /// </summary>
    /// <param name="report">与生成表单时一致的服务端报表定义。</param>
    /// <param name="fields">POST 表单字段，每个值独立一项。仅处理 ar-param. 前缀，保留重复项用于校验。</param>
    /// <exception cref="ArgumentNullException">报表或字段集合为 null。</exception>
    /// <exception cref="InvalidOperationException">未启用参数面板或允许的名称与模板不符。</exception>
    /// <exception cref="ArgumentException">报表参数缺失、重复或超出允许范围。</exception>
    /// <exception cref="FormatException">输入值不符合声明类型或取值范围。</exception>
    public void ApplyParameterForm(ReportDocument report, IEnumerable<KeyValuePair<string, string>> fields)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(fields);
        WebParameterForm.Apply(report, this, fields);
    }
}
