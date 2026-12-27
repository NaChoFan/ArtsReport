namespace Demo.WinForms.Services;

/// <summary>
/// 抽象 WinForms 宿主提供的系统交互能力（保存/打开文件对话框、确认框、剪贴板与外部文件打开）。
/// </summary>
public interface IWinFormsShellService
{
    /// <summary>
    /// 弹出系统保存文件对话框。
    /// </summary>
    /// <param name="suggestedFileName">默认建议文件名。</param>
    /// <param name="filter">文件扩展名过滤条件。</param>
    /// <returns>用户选中的绝对路径；取消时返回 <see langword="null"/>。</returns>
    string? PickSaveFile(string suggestedFileName, string filter);

    /// <summary>
    /// 弹出系统打开文件对话框。
    /// </summary>
    /// <param name="title">对话框标题。</param>
    /// <param name="initialDirectory">默认目录。</param>
    /// <returns>用户选中的绝对路径；取消时返回 <see langword="null"/>。</returns>
    string? PickOpenTemplate(string title, string initialDirectory);

    /// <summary>
    /// 弹出模态确认对话框。
    /// </summary>
    /// <param name="title">弹窗标题。</param>
    /// <param name="message">确认提示内容。</param>
    /// <returns>用户确认返回 <see langword="true"/>，否则返回 <see langword="false"/>。</returns>
    bool Confirm(string title, string message);

    /// <summary>
    /// 将文本复制到系统剪贴板。
    /// </summary>
    /// <param name="text">待复制文本。</param>
    void CopyText(string text);

    /// <summary>
    /// 使用操作系统默认程序打开指定文件。
    /// </summary>
    /// <param name="filePath">文件绝对路径。</param>
    void OpenFile(string filePath);

    /// <summary>
    /// 在 Windows 资源管理器中定位并打开目标文件所在目录。
    /// </summary>
    /// <param name="filePath">文件绝对路径。</param>
    void OpenContainingFolder(string filePath);
}
