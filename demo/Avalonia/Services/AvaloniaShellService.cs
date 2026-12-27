using Demo.Avalonia.Views;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;

namespace Demo.Avalonia.Services;

/// <summary>
/// Avalonia 平台下的 <see cref="IDesktopShellService"/> 实现，封装跨平台存储选择器、剪贴板与外部进程启动。
/// </summary>
public sealed class AvaloniaShellService : IDesktopShellService
{
    private readonly Window _owner;

    /// <summary>
    /// 创建绑定到指定主窗口的 Avalonia 壳层交互服务。
    /// </summary>
    /// <param name="owner">作为对话框宿主的主窗口。</param>
    public AvaloniaShellService(Window owner)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
    }

    /// <inheritdoc />
    public async Task<string?> PickSavePdfAsync(string suggestedFileName)
    {
        IStorageFile? file = await _owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = suggestedFileName,
            FileTypeChoices = [new FilePickerFileType("PDF 文件") { Patterns = ["*.pdf"] }]
        });

        if (file is null)
        {
            return null;
        }

        using (file)
        {
            return file.TryGetLocalPath() ?? throw new InvalidOperationException("请选择本地文件系统中的输出路径。");
        }
    }

    /// <inheritdoc />
    public async Task<string?> PickOpenTemplateAsync(string title)
    {
        IReadOnlyList<IStorageFile> files = await _owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("报表模板") { Patterns = ["*.json", "*.xml", "*.frx"] }]
        });

        if (files.Count == 0)
        {
            return null;
        }

        using IStorageFile chosen = files[0];
        return chosen.TryGetLocalPath() ?? throw new InvalidOperationException("请选择本地模板文件。");
    }

    /// <inheritdoc />
    public async Task<bool> ConfirmAsync(string message)
    {
        var dialog = new PrintConfirmation { DataContext = message };
        return await dialog.ShowDialog<bool>(_owner);
    }

    /// <inheritdoc />
    public async Task CopyTextAsync(string text)
    {
        if (_owner.Clipboard is not null)
        {
            await _owner.Clipboard.SetTextAsync(text);
        }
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

        if (OperatingSystem.IsWindows())
        {
            Process.Start(new ProcessStartInfo("explorer.exe", File.Exists(filePath) ? $"/select,\"{filePath}\"" : $"\"{directory}\"")
            {
                UseShellExecute = true
            });
            return;
        }

        Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true });
    }
}
