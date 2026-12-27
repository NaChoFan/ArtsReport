namespace FastReport.Utils;

/// <summary>导入、准备或编译报表失败时交给旧宿主处理的异常。</summary>
public sealed class CompilerException : Exception
{
    /// <summary>保留引擎返回的诊断，是否向调用者公开由宿主决定。</summary>
    public CompilerException(string message) : base(message) { }
}
