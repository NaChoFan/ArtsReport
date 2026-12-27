namespace Demo.Wpf.Services;

/// <summary>
/// 无界面自动化自检使用的空壳交互实现，不弹出系统对话框、不操作剪贴板或外部进程。
/// </summary>
public sealed class HeadlessShellService : IDesktopShellService
{
    /// <inheritdoc />
    public Task<string?> PickSaveFileAsync(string suggestedFileName, string filter) => Task.FromResult<string?>(null);

    /// <inheritdoc />
    public Task<string?> PickOpenTemplateAsync(string title, string initialDirectory) => Task.FromResult<string?>(null);

    /// <inheritdoc />
    public Task<bool> ConfirmAsync(string title, string message) => Task.FromResult(false);

    /// <inheritdoc />
    public Task CopyTextAsync(string text) => Task.CompletedTask;

    /// <inheritdoc />
    public void OpenFile(string filePath)
    {
    }

    /// <inheritdoc />
    public void OpenContainingFolder(string filePath)
    {
    }
}
