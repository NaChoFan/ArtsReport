using ArtsReport.Wpf.Services;
using ArtsReport.Printing.Core;
namespace ArtsReport.Wpf;
/// <summary>内置原生预览与唯一WASM设计窗口的WPF入口，构造不创建窗口或服务。</summary>
public sealed class Report : Integration.Report
{
    private readonly ReportWindowService _ui;
    /// <summary>创建报表，在WPF按钮的UI线程await ShowAsync/DesignAsync即可。</summary>
    /// <param name="printing">可选打印策略；构造和预览不查询设备。</param>
    public Report(IPrintService? printing=null):this(new ReportWindowService { UseWindowsPrintDialog = printing is null },printing) { }
    private Report(ReportWindowService ui,IPrintService? printing):base(ui,printing)=>_ui=ui;
    internal event Action WindowOpened { add=>_ui.WindowOpened+=value;remove=>_ui.WindowOpened-=value;}
    internal int DesignSaveVersion=>_ui.DesignSaveVersion;
}
