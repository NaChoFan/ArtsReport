using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Demo.Warehouse.Data;
using Demo.Warehouse.Services;

namespace Demo.Warehouse.ViewModels;

/// <summary>配置演示数据文件。现有库先只读检查报表视图，新库仅在保存时创建。</summary>
internal sealed class ConnectionViewModel : ObservableObject
{
    private readonly WarehouseSession _session;
    private readonly IWorkspaceDialogs _dialogs;
    private string _path;
    private string _message = "";
    private bool _create;

    /// <summary>读取当前连接，所有选择暂存至点击保存。</summary>
    /// <param name="session">当前仓储应用的业务会话。</param>
    /// <param name="dialogs">文件选择服务。</param>
    public ConnectionViewModel(WarehouseSession session, IWorkspaceDialogs dialogs)
    {
        _session = session;
        _dialogs = dialogs;
        _path = session.DatabasePath;
        OpenCommand = new RelayCommand(() => Choose(_dialogs.DatabaseFile(false), false));
        NewCommand = new RelayCommand(() => Choose(_dialogs.DatabaseFile(true), true));
        DefaultCommand = new RelayCommand(() => Choose(_session.DefaultDatabase, false));
        TestCommand = new RelayCommand(() => Apply(false));
        SaveCommand = new RelayCommand(() => Apply(true));
    }

    /// <summary>只有在新连接验证通过并切换成功时通知窗口结束。</summary>
    public event Action? Completed;
    /// <summary>当前选择的本机 SQLite 文件。</summary>
    public string DatabasePath { get => _path; private set => SetProperty(ref _path, value); }
    /// <summary>连接测试反馈或创建新库的说明。</summary>
    public string Message { get => _message; private set => SetProperty(ref _message, value); }
    /// <summary>是否已应用新的数据源配置。</summary>
    public bool Saved { get; private set; }
    /// <summary>定位已有演示库。</summary>
    public ICommand OpenCommand { get; }
    /// <summary>选择新建空白库位置。</summary>
    public ICommand NewCommand { get; }
    /// <summary>回到首次启动的样例库。</summary>
    public ICommand DefaultCommand { get; }
    /// <summary>仅读取两个报表视图进行验证。</summary>
    public ICommand TestCommand { get; }
    /// <summary>切换当前使用的服务与后续重启时的数据库。</summary>
    public ICommand SaveCommand { get; }

    /// <summary>仅更新待保存路径，选择取消时保留原状态。</summary>
    /// <param name="path">文件选择结果。</param>
    /// <param name="create">是否创建无示例单据的数据库。</param>
    private void Choose(string? path, bool create)
    {
        if (path == null) return;
        DatabasePath = path;
        _create = create;
        Message = create ? "保存时创建商品档案，初始库存为零。请先办理采购入库。" : "";
    }

    /// <summary>测试连接或保存。避免将空库创建操作作用到已有文件。</summary>
    /// <param name="save">为真则在验证后保存并关闭对话框。</param>
    private void Apply(bool save)
    {
        try
        {
            if (_create)
            {
                if (File.Exists(DatabasePath)) throw new IOException("该文件已存在，请另选新文件名。");
                Message = "尚未创建，保存并连接时才会写入新库。";
            }
            else
            {
                var counts = new WarehouseStore(DatabasePath).Inspect();
                Message = $"连接成功，共 {counts.Documents} 张单据、{counts.Lines} 行明细。";
            }
            if (!save) return;
            _session.Connect(DatabasePath, seedDocuments: !_create);
            Saved = true;
            Completed?.Invoke();
        }
        catch (Exception ex)
        {
            Message = $"连接未生效。{ex.Message}";
        }
    }
}
