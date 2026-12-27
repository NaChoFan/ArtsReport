using ArtsReport.Layout;

namespace ArtsReport.Compatibility.FastReport;

/// <summary>从原生FPX恢复的页面结果，保留结构来源；它不是再次Prepare后的模板，也不授予脚本执行权限。</summary>
public sealed class FpxPreparedLayoutDocument
{
    internal FpxPreparedLayoutDocument(FpxPreparedXmlDocument source, ReportLayoutDocument layout, bool pictureResourcesMapped)
    { Source = source; Layout = layout; PictureResourcesMapped = pictureResourcesMapped; }

    /// <summary>本次资源分区是否已完整映射为准备图片；含未引用或未知资源时为false，保存仍须拒绝有损丢弃。</summary>
    public bool PictureResourcesMapped { get; }

    /// <summary>恢复后的可渲染布局，坐标为毫米；调用方可编辑，与现有准备布局契约一致。</summary>
    public ReportLayoutDocument Layout { get; }

    /// <summary>原结构及资源/书签/目录元数据，此阶段未恢复的非页面能力不冒充已支持。</summary>
    public FpxPreparedXmlDocument Source { get; }

    /// <summary>准备文件中记录的标题，不取当前模板名。</summary>
    public string Title => Source.Title;

    /// <summary>与当前准备布局同批的不可变信息，不从宿主当前模板重新取值。</summary>
    public FpxReportInfo ReportInfo => Source.ReportInfo;
}
