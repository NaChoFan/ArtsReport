using System.Diagnostics;

namespace Demo.WinForms.Services;

/// <summary>
/// WinForms 平台的 <see cref="IWinFormsShellService"/> 实现，封装系统标准对话框与剪贴板。
/// </summary>
public sealed class WinFormsShellService : IWinFormsShellService
{
    private readonly IWin32Window _owner;

    /// <summary>
    /// 创建绑定到指定父窗体的 WinForms 交互服务。
    /// </summary>
    /// <param name="owner">模态对话框的宿主窗体。</param>
    public WinFormsShellService(IWin32Window owner)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
    }

    /// <inheritdoc />
    public string? PickSaveFile(string suggestedFileName, string filter)
    {
        using var dialog = new SaveFileDialog
        {
            FileName = suggestedFileName,
            Filter = filter
        };

        return dialog.ShowDialog(_owner) == DialogResult.OK ? dialog.FileName : null;
    }

    /// <inheritdoc />
    public string? PickOpenTemplate(string title, string initialDirectory)
    {
        using var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = "报表模板 (*.json;*.xml;*.frx)|*.json;*.xml;*.frx",
            InitialDirectory = Directory.Exists(initialDirectory) ? initialDirectory : AppContext.BaseDirectory
        };

        return dialog.ShowDialog(_owner) == DialogResult.OK ? dialog.FileName : null;
    }

    /// <inheritdoc />
    public bool Confirm(string title, string message)
    {
        return MessageBox.Show(_owner, message, title, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK;
    }

    /// <inheritdoc />
    public void CopyText(string text)
    {
        Clipboard.SetText(text);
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
