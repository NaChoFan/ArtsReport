namespace ArtsReport.Layout;

/// <summary>分页器在最后允许页的页脚完成后退出当前文档；仅供同一布局遍捕获，不当作取消或公开错误。</summary>
internal sealed class ReportPageLimitReachedException(ReportLayoutDocument document) : Exception
{
    /// <summary>产生停止信号的文档身份，防止嵌套调用误吞其他文档的退出。</summary>
    internal ReportLayoutDocument Document { get; } = document;
}
