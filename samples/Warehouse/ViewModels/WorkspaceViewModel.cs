using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Demo.Warehouse.Models;
using Demo.Warehouse.Printing;
using Demo.Warehouse.Services;

namespace Demo.Warehouse.ViewModels;

/// <summary>单仓工作台，负责历史单据筛选、选单、过账以及报表操作的状态协调。</summary>
internal sealed partial class WorkspaceViewModel : ObservableObject
{
    private readonly WarehouseSession _session;
    private readonly IWorkspaceDialogs _dialogs;
    private readonly WarehousePrinter _printer = new();
    private IReadOnlyList<StockDocument> _all = [];
    private IReadOnlyList<StockDocument> _documents = [];
    private StockDocument? _selected;
    private string _search = "";
    private int _filter;
    private bool _busy;
    private string _status = "就绪";
    private int _sourceIndex;
    private string? _printerName;
    private string _copies = "1";
    private IReadOnlyList<string> _printers = [];

    /// <summary>加载实际库中的已过账单据；启动时不提交打印任务。</summary>
    /// <param name="session">模板及数据库工作区。</param>
    /// <param name="dialogs">窗口服务。</param>
    public WorkspaceViewModel(WarehouseSession session, IWorkspaceDialogs dialogs)
    {
        _session = session;
        _dialogs = dialogs;
        _sourceIndex = session.HasSavedConnection ? 1 : 0;
        ActionCommand = new AsyncRelayCommand<string>(ExecuteAsync);
        Reload();
        Status = session.ConnectionWarning ?? "请选择单据查看明细，或新建入库、出库业务。";
    }

    /// <summary>同一时刻仅允许一次报表操作，避免窗口重入和重复提交。</summary>
    public ICommand ActionCommand { get; }
    /// <summary>当前工作区是否允许修改选择和业务参数。</summary>
    public bool Interactive => !_busy;
    /// <summary>状态栏最近一次操作的可读结果。</summary>
    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    /// <summary>筛选后的单据，按过账由新到旧排列。</summary>
    public IReadOnlyList<StockDocument> Documents { get => _documents; private set => SetProperty(ref _documents, value); }
    /// <summary>当前业务单据，空库或无匹配项时为空。</summary>
    public StockDocument? Selected
    {
        get => _selected;
        set
        {
            if (!SetProperty(ref _selected, value)) return;
            OnPropertyChanged(nameof(HasDocument));
            OnPropertyChanged(nameof(PartnerLabel));
            OnPropertyChanged(nameof(SourceHint));
        }
    }

    /// <summary>是否可以对所选单据执行输出。</summary>
    public bool HasDocument => Selected != null;
    /// <summary>按出入库方向显示的单位角色。</summary>
    public string PartnerLabel => Selected?.IsInbound == true ? "供应商" : "客户";
    /// <summary>按单号、客户或供应商名称搜索的关键字。</summary>
    public string Search
    {
        get => _search;
        set { if (SetProperty(ref _search, value)) ApplyFilter(Selected?.Number); }
    }

    /// <summary>零为全部，第一项为入库，第二项为出库。</summary>
    public int Filter
    {
        get => _filter;
        set { if (SetProperty(ref _filter, value)) ApplyFilter(Selected?.Number); }
    }

    /// <summary>零使用业务对象快照，一使用绑定单号的只读 SQL。</summary>
    public int SourceIndex
    {
        get => _sourceIndex;
        set { if (SetProperty(ref _sourceIndex, value)) OnPropertyChanged(nameof(SourceHint)); }
    }

    /// <summary>告诉开发者本次报表的数据来自哪个调用。</summary>
    public string SourceHint => SourceIndex == 1
        ? $"SQLite 只读查询  ·  Number = {Selected?.Number}"
        : "注入 Header、Lines 两张表，报表无需查询数据库";

    /// <summary>当前库路径，仅用于提示，打印和预览共用相同连接。</summary>
    public string DatabasePath => _session.DatabasePath;
    /// <summary>当前 Windows 打印队列名称，无可用设备时为空列表。</summary>
    public IReadOnlyList<string> Printers { get => _printers; private set => SetProperty(ref _printers, value); }
    /// <summary>用户明确选择的队列。未选择时仍可打开普通打印窗口。</summary>
    public string? PrinterName
    {
        get => _printerName;
        set
        {
            if (!SetProperty(ref _printerName, value)) return;
            OnPropertyChanged(nameof(CanPrintSilently));
            OnPropertyChanged(nameof(PrinterHint));
            if (!string.IsNullOrWhiteSpace(value)) Status = $"已选择打印设备 {value}。";
        }
    }

    /// <summary>保存原始输入，提交前校验整数字符串。</summary>
    public string Copies { get => _copies; set => SetProperty(ref _copies, value); }
    /// <summary>未指定设备或选择常见交互式队列时禁止点击静默打印，提交时仍检查实际端口。</summary>
    public bool CanPrintSilently => !string.IsNullOrWhiteSpace(PrinterName) && !WarehousePrinter.RequiresInteraction(PrinterName);
    /// <summary>持续提示当前队列的输出方式，避免误把 PDF 文件当作纸质单据。</summary>
    public string PrinterHint => PrinterName switch
    {
        null or "" => "点击「打印…」在系统窗口选择打印机。静默打印需先选定实体设备。",
        var name when name.Contains("PDF", StringComparison.OrdinalIgnoreCase) =>
            "当前是 PDF 虚拟打印机。点击「打印…」并选择文件保存位置。需要出纸请改选实体打印机。",
        _ when !CanPrintSilently => "当前设备需要交互，请点击「打印…」并按系统提示操作。",
        _ => "「打印…」会打开系统打印窗口。「静默打印」会直接发送到选定设备，请先核对设备和份数。"
    };

    /// <summary>异步读取队列，无打印机或后台服务异常不影响报表业务。</summary>
    /// <returns>刷新已安装打印机的任务。</returns>
    public async Task LoadPrintersAsync()
    {
        try
        {
            SetPrinters(await Task.Run(_printer.ListPrinters));
        }
        catch (Exception ex)
        {
            SetPrinters([]);
            Status = $"读取打印机失败，仍可演练。{ex.Message}";
        }
    }

    /// <summary>刷新可选队列，仅保留仍然存在的明确选择，不自动改用其他打印机。</summary>
    /// <param name="printers">最新可用的队列名称，查询失败或无设备时传空列表。</param>
    internal void SetPrinters(IReadOnlyList<string> printers)
    {
        string? previous = PrinterName;
        Printers = printers;
        PrinterName = printers.FirstOrDefault(n => n == previous);
        if (PrinterName is null && previous is not null)
            Status = "原打印机已不可用，请重新选择。";
    }

    /// <summary>数据库或单据发生改变时重读列表，新单和切换库后重置搜索条件。</summary>
    /// <param name="number">优先定位的单号。</param>
    /// <param name="clear">是否清除方向和搜索条件。</param>
    private void Reload(string? number = null, bool clear = false)
    {
        if (clear)
        {
            _filter = 0;
            _search = "";
            OnPropertyChanged(nameof(Filter));
            OnPropertyChanged(nameof(Search));
        }
        _all = _session.Store.ListDocuments();
        ApplyFilter(number);
    }

    /// <summary>将筛选结果与选中的详情保持一致，避免无结果时仍打印上一张单。</summary>
    /// <param name="number">筛选后仍希望保留的单号。</param>
    private void ApplyFilter(string? number)
    {
        string search = Search.Trim();
        Documents = _all.Where(d => (Filter == 0 || d.IsInbound == (Filter == 1)) &&
            (d.Number.Contains(search, StringComparison.OrdinalIgnoreCase) ||
            d.Partner.Contains(search, StringComparison.OrdinalIgnoreCase))).ToArray();
        Selected = Documents.FirstOrDefault(d => d.Number == number) ?? Documents.FirstOrDefault();
    }
}
