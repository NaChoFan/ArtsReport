using System.Windows;
using Demo.Warehouse.Services;
using Demo.Warehouse.ViewModels;
using Microsoft.Win32;

namespace Demo.Warehouse.Views;

/// <summary>集中处理 WPF 窗口、文件选择及确认框的所有权。</summary>
internal sealed class WorkspaceDialogs(Window owner) : IWorkspaceDialogs
{
    /// <inheritdoc />
    public void Edit(EntryViewModel entry)
    {
        var window = new EntryWindow { Owner = owner, DataContext = entry };
        entry.Completed += window.Close;
        try { window.ShowDialog(); }
        finally { entry.Completed -= window.Close; }
    }

    /// <inheritdoc />
    public void Configure(ConnectionViewModel settings)
    {
        var window = new ConnectionWindow { Owner = owner, DataContext = settings };
        settings.Completed += window.Close;
        try { window.ShowDialog(); }
        finally { settings.Completed -= window.Close; }
    }

    /// <inheritdoc />
    public string? DatabaseFile(bool create)
    {
        FileDialog dialog = create
            ? new SaveFileDialog { Title = "新建空白业务库", FileName = "新仓库.db", DefaultExt = ".db" }
            : new OpenFileDialog { Title = "打开已初始化的仓储演示库", CheckFileExists = true };
        dialog.Filter = "仓储演示库 (*.db;*.sqlite)|*.db;*.sqlite";
        return dialog.ShowDialog(owner.OwnedWindows.OfType<ConnectionWindow>().FirstOrDefault() ?? owner) == true
            ? dialog.FileName : null;
    }

    /// <inheritdoc />
    public string? ExportFile(string name, string extension)
    {
        var picker = new SaveFileDialog
        {
            FileName = $"{name}.{extension}", DefaultExt = "." + extension,
            Filter = $"{extension.ToUpperInvariant()} 文件|*.{extension}", OverwritePrompt = true
        };
        return picker.ShowDialog(owner) == true ? picker.FileName : null;
    }

    /// <inheritdoc />
    public bool ConfirmReset(string title) => MessageBox.Show(owner,
        $"将备份当前{title}模板并恢复内置版式。已过账数据保持不变，是否继续？",
        "恢复模板", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    /// <inheritdoc />
    public void ShowError(string message) =>
        MessageBox.Show(owner, message, "操作未完成", MessageBoxButton.OK, MessageBoxImage.Warning);
}
