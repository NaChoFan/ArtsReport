using ArtsReport.Core;

namespace ArtsReport.Data;

/// <summary>一次读取并返回同组启用对象表；适用于共享根序列的主从物化，不代表自动发现子集合。</summary>
/// <remarks>每次报表解析重新调用。实现不得跨调用保存业务行或保留上下文；应响应取消并释放自己的枚举器，不释放宿主业务对象。</remarks>
public interface IReportObjectDataBatch
{
    /// <summary>解析本次请求的全部表；返回名称须与请求逐一对应，不允许缺表、额外表或大小写重复表。</summary>
    /// <param name="context">仅含启用成员的独立定义快照及本次参数，不含模板SQL或连接凭据。</param>
    /// <param name="cancellationToken">本次解析取消令牌。</param>
    /// <returns>本次物化结果。字段值保持CLR类型；复杂字段值仍由宿主管理，返回后不得并发修改结果。</returns>
    Task<IReadOnlyList<ReportDataTable>> ResolveAsync(ReportObjectDataBatchContext context, CancellationToken cancellationToken = default);
}

/// <summary>批次提供者的可选纯元数据预检；统一数据服务在任何数据读取前调用，必须不枚举业务数据或执行I/O。</summary>
public interface IReportObjectDataBatchPreflight
{
    /// <summary>校验本次注册域、关系和字段；失败应明确抛错，不能通过回退模板SQL补救。</summary>
    /// <param name="context">独立元数据快照和本次参数。</param>
    /// <param name="cancellationToken">本次取消令牌。</param>
    void Validate(ReportObjectDataBatchContext context, CancellationToken cancellationToken = default);
}

/// <summary>一次对象批次请求。源和字段是可供读取的独立快照，修改它们不会改写模板或改变要求返回的表名。</summary>
public sealed class ReportObjectDataBatchContext
{
    /// <summary>获取本次启用成员，顺序与模板一致；禁用成员不发布也不自动读取。</summary>
    public IReadOnlyList<ReportDataSource> Sources { get; }

    /// <summary>获取模板内仍绑定同一提供者的全部成员（含禁用成员）的独立快照。图提供者用它验证所需祖先没有被其他绑定替换或删除。</summary>
    public IReadOnlyList<ReportDataSource> RegisteredSources { get; }

    /// <summary>获取本次模板关系的独立快照，用于取数前验证图父子边；修改快照不影响模板。</summary>
    public IReadOnlyList<ReportDataRelation> Relations { get; }

    /// <summary>获取合并默认值和宿主覆盖的本次参数袋。不得在解析结束后保留它。</summary>
    public ReportParameterBag Parameters { get; }

    /// <summary>由统一数据服务创建本次请求，避免调用方绕过组校验。</summary>
    internal ReportObjectDataBatchContext(IReadOnlyList<ReportDataSource> sources, ReportParameterBag parameters, IReadOnlyList<ReportDataRelation> relations)
    {
        RegisteredSources = sources;
        Sources = Array.AsReadOnly(sources.Where(source => source.Enabled).ToArray());
        Parameters = parameters;
        Relations = relations;
    }
}
