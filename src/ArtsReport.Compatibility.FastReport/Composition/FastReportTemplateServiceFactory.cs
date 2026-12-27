using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

/// <summary>
/// 提供包含 FRX 兼容能力的模板服务创建方法。
/// </summary>
public static class FastReportTemplateServiceFactory
{
    /// <summary>
    /// 创建包含 JSON、XML 和 FRX 读取能力的模板服务。
    /// </summary>
    /// <returns>模板服务。</returns>
    public static ReportTemplateService Create() => Create(new FrxReportTemplateSerializer());

    /// <summary>创建设计器使用的模板服务，保留 FRX 的数据源限定字段，便于编辑时核对取值来源。</summary>
    /// <returns>JSON、XML 沿用默认读写策略，FRX 的字段显示策略仅作用于此服务。</returns>
    public static ReportTemplateService CreateForDesigner() => Create(new FrxReportTemplateSerializer { UseQualifiedFieldNames = true });

    /// <summary>统一注册三种模板格式，使设计器与常规宿主共用相同的格式识别和保存入口。</summary>
    /// <param name="frx">已选定读取策略的 FRX 序列化器。</param>
    /// <returns>当前调用者独立持有的模板服务。</returns>
    private static ReportTemplateService Create(FrxReportTemplateSerializer frx)
    {
        return new ReportTemplateService(
        [
            new JsonReportTemplateSerializer(),
            new XmlReportTemplateSerializer(),
            frx,
        ]);
    }
}
