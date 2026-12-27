using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>可选的宿主字体准备能力；布局前异步等待，不在同步测量中阻塞线程或重复求值报表。</summary>
public interface IReportTextMeasurerPreparation
{
    /// <summary>等待当前宿主字体资源就绪；失败应明确报告，不发布回退字体的临时尺寸。</summary>
    /// <param name="cancellationToken">取消准备操作。</param>
    Task PrepareAsync(CancellationToken cancellationToken = default);

    /// <summary>按模板声明准备字体；默认委托原入口，兼容不需要报表上下文的宿主。不得求值表达式或修改模板。</summary>
    /// <param name="report">即将布局的模板，包含静态字体及内联子报表。</param>
    /// <param name="cancellationToken">取消准备操作。</param>
    Task PrepareAsync(ReportDocument report, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        return PrepareAsync(cancellationToken);
    }
}
