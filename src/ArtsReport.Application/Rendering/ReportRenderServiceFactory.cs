using ArtsReport.Export.Common;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Excel.OpenDocument;
using ArtsReport.Export.Pdf;
using ArtsReport.Export.Word;
using ArtsReport.Rendering;

namespace ArtsReport.Application;

/// <summary>集中组装默认导出能力，供无界面的业务门面、服务端和原生编排共用。</summary>
public static class ReportRenderServiceFactory
{
    /// <summary>
    /// 创建支持当前内置输出格式的独立渲染服务；不启动 HTTP、窗口或打印任务。
    /// 需要替换导出器的宿主仍可通过 ReportRenderService 构造函数显式注入。
    /// </summary>
    /// <returns>不包含报表运行状态、可按请求使用的渲染服务。</returns>
    public static ReportRenderService CreateDefault() => new(
    [
        new HtmlReportRenderer(), new PdfReportExporter(), new XlsxReportExporter(),
        new DocxReportExporter(), new CsvReportExporter(), new SvgReportExporter(), new PngReportExporter(),
        new OdsReportExporter(), new RtfReportExporter(), new OdtReportExporter(), new XmlReportExporter(),
        .. ExtendedReportFormats.Formats.Select(ExtendedReportFormats.Create),
    ]);
}
