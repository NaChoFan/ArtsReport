using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace Demo.Wpf.Services;

/// <summary>
/// WPF 平台下的 <see cref="IDesktopShellService"/> 实现，封装系统对话框、剪贴板与资源管理器调用。
/// </summary>
public sealed class WpfShellService : IDesktopShellService
{
    private readonly Window _owner;

    /// <summary>
    /// 创建绑定到指定主窗口的 WPF 壳层交互服务。
    /// </summary>
    /// <param name="owner">作为模态对话框宿主的主窗口。</param>
    public WpfShellService(Window owner)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
    }

    /// <inheritdoc />
    public Task<string?> PickSaveFileAsync(string suggestedFileName, string filter)
    {
        var dialog = new SaveFileDialog
        {
            FileName = suggestedFileName,
            Filter = filter
        };

        string? result = dialog.ShowDialog(_owner) == true ? dialog.FileName : null;
        return Task.FromResult(result);
    }

    /// <inheritdoc />
    public Task<string?> PickOpenTemplateAsync(string title, string initialDirectory)
    {
        var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = "报表模板 (*.json;*.xml;*.frx)|*.json;*.xml;*.frx",
            InitialDirectory = Directory.Exists(initialDirectory) ? initialDirectory : AppContext.BaseDirectory
        };

        string? result = dialog.ShowDialog(_owner) == true ? dialog.FileName : null;
        return Task.FromResult(result);
    }

    /// <inheritdoc />
    public Task<bool> ConfirmAsync(string title, string message)
    {
        MessageBoxResult answer = MessageBox.Show(_owner, message, title, MessageBoxButton.OKCancel, MessageBoxImage.Question);
        return Task.FromResult(answer == MessageBoxResult.OK);
    }

    /// <inheritdoc />
    public Task CopyTextAsync(string text)
    {
        Clipboard.SetText(text);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public void OpenFile(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return;
        }

        Process.Start(new ProcessStartInfo(filePath) { UseShellExecute = true });
    }

    /// <inheritdoc />
    public void OpenContainingFolder(string filePath)
    {
        string? directory = File.Exists(filePath) ? Path.GetDirectoryName(filePath) : filePath;
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return;
        }

        Process.Start(new ProcessStartInfo("explorer.exe", File.Exists(filePath) ? $"/select,\"{filePath}\"" : $"\"{directory}\"")
        {
            UseShellExecute = true
        });
    }
}
