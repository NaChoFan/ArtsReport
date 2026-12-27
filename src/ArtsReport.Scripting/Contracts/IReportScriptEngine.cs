namespace ArtsReport.Scripting;

/// <summary>
/// 定义报表脚本执行引擎。
/// </summary>
public interface IReportScriptEngine
{
    /// <summary>
    /// 执行 C# 脚本并返回结果。
    /// </summary>
    /// <param name="script">C# 脚本文本。</param>
    /// <param name="options">脚本执行选项。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>脚本执行结果。</returns>
    Task<object?> ExecuteAsync(string script, ScriptExecutionOptions options, CancellationToken cancellationToken = default);
}
