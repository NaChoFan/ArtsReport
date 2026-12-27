namespace Demo.Avalonia.Services;

/// <summary>
/// 抽象 Avalonia 桌面宿主提供的系统交互能力（文件选择器、确认窗、剪贴板与外部打开），使 ViewModel 彻底脱离控件层。
/// </summary>
public interface IDesktopShellService
{
    /// <summary>
    /// 弹出系统保存文件选择器，供用户指定 PDF 输出路径。
    /// </summary>
    /// <param name="suggestedFileName">默认建议文件名。</param>
    /// <returns>本地绝对路径；取消时返回 <see langword="null"/>。</returns>
    Task<string?> PickSavePdfAsync(string suggestedFileName);

    /// <summary>
    /// 弹出系统打开文件选择器，供用户选择本地报表模板。
    /// </summary>
    /// <param name="title">对话框标题。</param>
    /// <returns>本地绝对路径；取消时返回 <see langword="null"/>。</returns>
    Task<string?> PickOpenTemplateAsync(string title);

    /// <summary>
    /// 弹出确认对话框，要求用户明确同意敏感操作（例如提交打印）。
    /// </summary>
    /// <param name="message">确认提示正文。</param>
    /// <returns>用户确认返回 <see langword="true"/>，取消返回 <see langword="false"/>。</returns>
    Task<bool> ConfirmAsync(string message);

    /// <summary>
    /// 将指定源码或文本复制到操作系统剪贴板。
    /// </summary>
    /// <param name="text">待复制文本。</param>
    /// <returns>复制完成任务。</returns>
    Task CopyTextAsync(string text);

    /// <summary>
    /// 使用操作系统默认关联程序打开指定生成文件。
    /// </summary>
    /// <param name="filePath">文件绝对路径。</param>
    void OpenFile(string filePath);

    /// <summary>
    /// 在系统文件管理器中打开目标文件所在目录。
    /// </summary>
    /// <param name="filePath">文件绝对路径。</param>
    void OpenContainingFolder(string filePath);
}
