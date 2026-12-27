using ArtsReport.Core;

namespace ArtsReport.Scripting.LanguageService;

/// <summary>
/// 表示报表脚本编辑器中的一条智能补全候选项。
/// </summary>
/// <param name="Label">在补全菜单中展示的主名称。</param>
/// <param name="InsertText">确认补全时实际插入的文本；为空时默认使用 <paramref name="Label"/>。</param>
/// <param name="Kind">候选项类别（如 property、method、variable、class、field、keyword、snippet、enum）。</param>
/// <param name="Detail">右侧显示的简短类型或签名说明。</param>
/// <param name="Documentation">候选详情区显示的中文说明文档。</param>
/// <param name="Boost">排序加权，数值越大越靠前。</param>
/// <param name="CursorOffsetDelta">插入文本后相对插入末尾的光标偏移，负数表示回退到括号或引号内。</param>
/// <param name="TriggerNextCompletion">插入后是否自动再次触发补全（例如插入 GetColumnValue("") 后弹出字段列表）。</param>
public sealed record ReportScriptCompletionItem(
    string Label,
    string InsertText,
    string Kind,
    string Detail,
    string Documentation,
    int Boost = 0,
    int CursorOffsetDelta = 0,
    bool TriggerNextCompletion = false);

/// <summary>
/// 表示一次报表脚本补全请求的返回结果。
/// </summary>
/// <param name="ReplaceStart">需要被候选项替换的起始字符偏移（含）。</param>
/// <param name="ReplaceEnd">需要被候选项替换的结束字符偏移（不含）。</param>
/// <param name="Items">按优先级排序的补全候选项集合。</param>
public sealed record ReportScriptCompletionResult(
    int ReplaceStart,
    int ReplaceEnd,
    IReadOnlyList<ReportScriptCompletionItem> Items);

/// <summary>
/// 表示报表脚本中光标悬停位置的符号说明信息。
/// </summary>
/// <param name="Title">符号标题或签名。</param>
/// <param name="Detail">类型或归属位置摘要。</param>
/// <param name="Documentation">中文用途说明。</param>
/// <param name="StartOffset">悬停命中的符号起始字符偏移。</param>
/// <param name="EndOffset">悬停命中的符号结束字符偏移。</param>
public sealed record ReportScriptHoverInfo(
    string Title,
    string Detail,
    string Documentation,
    int StartOffset,
    int EndOffset);

/// <summary>
/// 定义报表 C# 脚本语言服务契约，用于统一承接本地 Roslyn 补全与后续可选的远程语言服务扩展。
/// </summary>
public interface IReportScriptLanguageService
{
    /// <summary>
    /// 在不执行模板代码的前提下，根据报表模型与脚本光标位置计算智能补全候选项。
    /// </summary>
    /// <param name="report">当前正在编辑的报表文档。</param>
    /// <param name="scriptCode">当前脚本源码文本。</param>
    /// <param name="cursorOffset">光标在 <paramref name="scriptCode"/> 中的字符偏移。</param>
    /// <param name="explicitTrigger">是否为快捷键显式触发（如 Ctrl+Space）。</param>
    /// <param name="cancellationToken">可选取消令牌。</param>
    /// <returns>包含替换范围与候选项的补全结果。</returns>
    Task<ReportScriptCompletionResult> GetCompletionsAsync(
        ReportDocument report,
        string scriptCode,
        int cursorOffset,
        bool explicitTrigger,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 根据报表模型与脚本光标位置查询符号悬浮提示信息。
    /// </summary>
    /// <param name="report">当前正在编辑的报表文档。</param>
    /// <param name="scriptCode">当前脚本源码文本。</param>
    /// <param name="cursorOffset">光标在 <paramref name="scriptCode"/> 中的字符偏移。</param>
    /// <param name="cancellationToken">可选取消令牌。</param>
    /// <returns>命中符号时返回悬浮说明，否则返回空。</returns>
    Task<ReportScriptHoverInfo?> GetHoverAsync(
        ReportDocument report,
        string scriptCode,
        int cursorOffset,
        CancellationToken cancellationToken = default);
}
