using ArtsReport.Avalonia.Services;
using ArtsReport.Printing.Core;
namespace ArtsReport.Avalonia;
/// <summary>Avalonia报表入口，自带产品预览/设计窗口，构造不创建窗口或启动服务。</summary>
public sealed class Report : Integration.Report
{
    /// <summary>创建报表；在Avalonia UI线程按钮中await窗口方法即可。</summary>
    /// <param name="printing">可选打印策略，构造/预览不枚举打印设备。</param>
    public Report(IPrintService? printing=null):base(new ReportWindowService(),printing) { }
}
