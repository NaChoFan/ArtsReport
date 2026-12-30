using ArtsReport.WinForms.Services;
using ArtsReport.Printing.Core;

namespace ArtsReport.WinForms;

/// <summary>WinForms业务入口，内置产品窗口服务；继承唯一报表引擎API，构造不创建窗口或启动服务。</summary>
public sealed class Report : Integration.Report
{
    /// <summary>创建可在WinForms按钮中直接加载、导出和预览的报表；设备操作仍遵循打印服务策略。</summary>
    /// <param name="printing">可选可信打印服务。为空时直接打印使用平台队列，构造时不枚举设备。</param>
    public Report(IPrintService? printing = null) : base(new ReportWindowService(), printing) { }
}
