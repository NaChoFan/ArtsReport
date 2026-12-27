using ArtsReport.Core;

namespace ArtsReport.Viewer.Web.Navigation;

/// <summary>宿主为一个来源模板授权的一条明细路径。只接受内存中的报表对象，不解析文件名或 URL。</summary>
public sealed class WebReportDetailRoute
{
    /// <summary>获取允许发起点击的模板实例。同模板中的明细页沿用所属模板，按对象身份匹配。</summary>
    public required ReportDocument Source { get; init; }

    /// <summary>获取必须与链接目标逐字相同的别名或页面名。报表别名即使带扩展名也不会作为路径读取。</summary>
    public required string Target { get; init; }

    /// <summary>获取宿主已装入的目标报表。为空时只允许打开来源模板中同名的单个明细页。</summary>
    public ReportDocument? DetailReport { get; init; }

    /// <summary>获取允许接收点击值的目标参数完整路径，按模板参数规则忽略大小写。空值仅允许无参链接。</summary>
    public string? ParameterName { get; init; }

    /// <summary>
    /// 获取多值链接分隔符。默认为空表示只绑定指定参数。显式指定后按声明顺序绑定该参数的直接子参数，
    /// 分隔后项数必须与子参数数目完全相同。宿主可在此指定与模板一致的分隔符。
    /// </summary>
    public string? ValuesSeparator { get; init; }

    /// <summary>
    /// 获取宿主在点击时调用的授权和取数方法。输入是按目标参数声明转换的完整路径到值的映射和取消令牌。
    /// 每次返回独立选项和运行上下文。抛出异常或取消时保留当前预览与返回栈。
    /// </summary>
    public required Func<IReadOnlyDictionary<string, object?>, CancellationToken, ValueTask<WebReportPreviewOptions>> CreateOptionsAsync { get; init; }
}
