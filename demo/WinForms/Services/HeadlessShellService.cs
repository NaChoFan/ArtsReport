namespace Demo.WinForms.Services;

/// <summary>
/// 无界面自动化自检使用的空壳交互实现，不弹出系统对话框或访问剪贴板。
/// </summary>
public sealed class HeadlessShellService : IWinFormsShellService
{
    /// <inheritdoc />
    public string? PickSaveFile(string suggestedFileName, string filter) => null;

    /// <inheritdoc />
    public string? PickOpenTemplate(string title, string initialDirectory) => null;

    /// <inheritdoc />
    public bool Confirm(string title, string message) => false;

    /// <inheritdoc />
    public void CopyText(string text)
    {
    }

    /// <inheritdoc />
    public void OpenFile(string filePath)
    {
    }

    /// <inheritdoc />
    public void OpenContainingFolder(string filePath)
    {
    }
}
