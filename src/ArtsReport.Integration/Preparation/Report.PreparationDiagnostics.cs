using ArtsReport.Core;

namespace ArtsReport.Integration;

public partial class Report
{
    private ReportPreparationDiagnostic? _lastPreparationDiagnostic;

    /// <summary>最近一次被接受的准备所观察到的首个当前模板组件失败位置（含容器子组件）；没有可确认目标时为空，不代表准备成功。</summary>
    /// <remarks>仅模板元数据快照，不保留异常/业务值。新准备、成功模板或准备文件替换、Clear清除；被拒绝调用和失败加载不抢占。取消不制造目标，Prepare仍抛原异常；清理再次失败时快照可能描述先前组件错误而非最终聚合异常。不得在准备期间并发修改模型集合。</remarks>
    public ReportPreparationDiagnostic? LastPreparationDiagnostic
    {
        get { lock (_preparationGate) { ThrowIfDisposed(); return _lastPreparationDiagnostic; } }
    }

    /// <summary>复用布局真实归属通知，不凭同名对象或异常文本猜目标；先到的细定位不被外层组件粗定位覆盖。</summary>
    private void ObservePreparationFailure(ReportDocument owner, ReportComponent component,
        (string? Property, int? Ordinal, int? Character) detail)
    {
        lock (_preparationGate)
        {
            if (_disposed || !ReferenceEquals(_document, owner) || _preparationCancellation is null
                || _preparationCancellation.IsCancellationRequested || _lastPreparationDiagnostic is not null) return;
            string? path = FindPreparationComponentPath(owner, component);
            if (path is null) return; // Table内部临时Text或其他模板组件不能按同名冒认当前模板。
            _lastPreparationDiagnostic = new()
            {
                ComponentName = component.Name, ComponentType = component.GetType().Name, Path = path,
                Property = detail.Property, FragmentOrdinal = detail.Ordinal, Character = detail.Character,
            };
        }
    }

    /// <summary>组件查找和诊断共用同一带路径遍历，不持有模型/行引用，不跨独立子报表命名域。</summary>
    private static string? FindPreparationComponentPath(ReportDocument owner, ReportComponent component)
    {
        foreach (var (node, path) in EnumerateTemplateNodes(owner, includePaths: true))
            if (ReferenceEquals(node, component)) return path;
        return null;
    }
}
