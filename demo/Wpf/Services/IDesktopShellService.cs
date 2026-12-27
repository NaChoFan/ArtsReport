namespace Demo.Wpf.Services;

/// <summary>
/// 抽象桌面宿主提供的系统交互能力（文件对话框、确认弹窗、剪贴板与外部打开），使 ViewModel 彻底脱离具体窗口控件。
/// </summary>
public interface IDesktopShellService
{
    /// <summary>
    /// 弹出系统保存文件对话框，供用户选择输出文件路径。
    /// </summary>
    /// <param name="suggestedFileName">默认建议文件名。</param>
    /// <param name="filter">文件类型过滤器描述。</param>
    /// <returns>用户确认的路径；取消选择时返回 <see langword="null"/>。</returns>
    Task<string?> PickSaveFileAsync(string suggestedFileName, string filter);

    /// <summary>
    /// 弹出系统打开文件对话框，供用户选择已有报表模板。
    /// </summary>
    /// <param name="title">对话框标题。</param>
    /// <param name="initialDirectory">默认打开目录。</param>
    /// <returns>用户选中的文件绝对路径；取消时返回 <see langword="null"/>。</returns>
    Task<string?> PickOpenTemplateAsync(string title, string initialDirectory);

    /// <summary>
    /// 弹出模态确认对话框（例如提交真实打印前要求用户明确同意）。
    /// </summary>
    /// <param name="title">弹窗标题。</param>
    /// <param name="message">确认提示正文。</param>
    /// <returns>用户点击确认返回 <see langword="true"/>，否则返回 <see langword="false"/>。</returns>
    Task<bool> ConfirmAsync(string title, string message);

    /// <summary>
    /// 将指定文本复制到操作系统剪贴板。
    /// </summary>
    /// <param name="text">待复制的源码或路径文本。</param>
    /// <returns>复制完成任务。</returns>
    Task CopyTextAsync(string text);

    /// <summary>
    /// 使用操作系统默认关联程序打开指定生成文件。
    /// </summary>
    /// <param name="filePath">已落盘的文件绝对路径。</param>
    void OpenFile(string filePath);

    /// <summary>
    /// 在系统文件资源管理器中定位并打开目标文件所在目录。
    /// </summary>
    /// <param name="filePath">目标文件绝对路径。</param>
    void OpenContainingFolder(string filePath);
}
