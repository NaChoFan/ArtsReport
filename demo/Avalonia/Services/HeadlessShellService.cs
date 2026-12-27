namespace Demo.Avalonia.Services;

/// <summary>
/// 无界面自动化自检使用的空壳交互实现，不弹出对话框或访问剪贴板。
/// </summary>
public sealed class HeadlessShellService : IDesktopShellService
{
    /// <inheritdoc />
    public Task<string?> PickSavePdfAsync(string suggestedFileName) => Task.FromResult<string?>(null);

    /// <inheritdoc />
    public Task<string?> PickOpenTemplateAsync(string title) => Task.FromResult<string?>(null);

    /// <inheritdoc />
    public Task<bool> ConfirmAsync(string message) => Task.FromResult(false);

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
