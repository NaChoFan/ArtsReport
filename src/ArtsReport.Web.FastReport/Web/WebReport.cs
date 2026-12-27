using ArtsReport.Web.Designer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Html;
using Microsoft.Extensions.DependencyInjection;

namespace FastReport.Web;

/// <summary>供 MVC 控制器直接构造的 Web 报表。每次请求单独创建。</summary>
public sealed class WebReport
{
    /// <summary>基础报表和数据注册入口。</summary>
    public Report Report { get; } = new();
    /// <summary>选择设计或预览。</summary>
    public WebReportMode Mode { get; set; }
    /// <summary>设计器及保存参数。</summary>
    public DesignerOptions Designer { get; } = new();
    /// <summary>预览工具栏设置。</summary>
    public ToolbarOptions Toolbar { get; } = new();
    /// <summary>嵌入窗口的目标宽度，纯数字按像素解释。</summary>
    public string Width { get; set; } = "100%";
    /// <summary>嵌入窗口的目标高度，纯数字按像素解释。</summary>
    public string Height { get; set; } = "700";
    /// <summary>宿主是否向调用方显示详细诊断，默认关闭。</summary>
    public bool Debug { get; set; }

    /// <summary>返回可直接插入弹窗的 HTML。设计模式需在已注册中间件的请求内调用。</summary>
    public async Task<HtmlString> Render()
    {
        if (Mode == WebReportMode.Preview) return new HtmlString(Report.Prepared.Content);
        var context = new HttpContextAccessor().HttpContext ?? throw new InvalidOperationException("请先注册 AddFastReport 并在请求内打开设计器。");
        return await context.RequestServices.GetRequiredService<DesignSessions>().OpenAsync(this, context).ConfigureAwait(false);
    }
}
