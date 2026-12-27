using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>将核心参数树的结构拒绝转换为设计期提示；不复制遍历规则、不猜运行值或放宽核心约束。</summary>
internal static class DesignerParameterSchema
{
    internal const string ErrorMessage = "参数树结构无效：请检查空名称/节点、重复完整路径、共享/循环节点或深度/节点上限，修正后再验证表达式。";

    /// <summary>仍由核心完整枚举且遵循原预算；失败不返回部分树，不显示异常正文或默认值。</summary>
    internal static bool TryRead(ReportDocument report, out IReadOnlyList<(string FullName, ReportParameter Parameter)> entries)
    {
        try { entries = ReportParameterTree.Enumerate(report.Parameters); return true; }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException) { entries = []; return false; }
    }
}
