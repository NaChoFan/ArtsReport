using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using ArtsReport.Avalonia.Preview;

namespace ArtsReport.Avalonia.Views;

/// <summary>预览视图只承载声明式布局、文件位置选择和用户确认，报表操作由预览模型串行执行。</summary>
internal partial class PreviewWindow : Window
{
    /// <summary>加载视图。未设置模型时不读取模板、业务数据或打印机。</summary>
    public PreviewWindow() => AvaloniaXamlLoader.Load(this);

    /// <summary>弹出本地保存对话框，不提前创建或修改目标文件。</summary>
    /// <param name="extension">当前导出格式的小写扩展名，不含点号。</param>
    /// <returns>用户确认的本地路径，取消时返回空。</returns>
    /// <exception cref="InvalidOperationException">目标不支持本地原子写入。</exception>
    internal async Task<string?> SelectExportPathAsync(string extension)
    {
        using var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "导出当前预览",
            SuggestedFileName = $"report.{extension}",
            DefaultExtension = extension,
            ShowOverwritePrompt = true,
            FileTypeChoices = [new($"{extension.ToUpperInvariant()} 文件") { Patterns = [$"*.{extension}"] }],
        });
        if (file is null) return null;
        return file.TryGetLocalPath() ?? throw new InvalidOperationException("请选择本地文件系统中的输出路径。");
    }

    /// <summary>在当前预览上方显示打印范围。关闭或取消确认框均不提交打印。</summary>
    /// <param name="message">包含整单或断打范围及页数的确认文字。</param>
    /// <returns>仅用户明确点击确认时返回真。</returns>
    internal Task<bool> ConfirmPrintAsync(string message) =>
        new PrintConfirmation { DataContext = message }.ShowDialog<bool>(this);
}
