using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace Demo.DllReference.Examples;

/// <summary>
/// 演示通过 Integration 包加载外部模板与业务 JSON 文件，校验数据源并导出 PDF。
/// </summary>
public static class DllIntegrationRunner
{
    /// <summary>
    /// 读取宿主提供的模板与 JSON 数据，验证模板已启用 <c>Items</c> 数据源后生成新 PDF 文件。
    /// </summary>
    /// <param name="templatePath">模板文件路径（支持 <c>.artsreport.json</c>、<c>.artsreport.xml</c>、<c>.frx</c>）。</param>
    /// <param name="dataJsonPath">包含 <c>Items</c> 明细数组的 JSON 文件路径。</param>
    /// <param name="outputPdfPath">新建的 PDF 输出路径；为防误覆盖，目标文件不得预先存在。</param>
    /// <param name="caption">报表标题参数，默认值为“销售发货单”。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>成功写入的 PDF 字节数。</returns>
    /// <exception cref="ArgumentException">当模板未声明已启用的 <c>Items</c> 数据源时抛出。</exception>
    public static async Task<int> ExportPdfAsync(
        string templatePath,
        string dataJsonPath,
        string outputPdfPath,
        string caption = "销售发货单",
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(templatePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(dataJsonPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPdfPath);

        string fullTemplatePath = Path.GetFullPath(templatePath);
        string fullDataPath = Path.GetFullPath(dataJsonPath);
        string fullOutputPath = Path.GetFullPath(outputPdfPath);

        // 第 1 步：创建 Report 实例并按扩展名加载外部模板文件。
        using var report = new Report();
        await report.LoadAsync(fullTemplatePath, cancellationToken).ConfigureAwait(false);

        bool hasEnabledItems = report.Document.DataSources.Any(source =>
            source.Enabled && string.Equals(source.Name, "Items", StringComparison.OrdinalIgnoreCase));
        if (!hasEnabledItems)
        {
            throw new ArgumentException("模板必须包含已启用的 Items 数据源。", nameof(templatePath));
        }

        // 第 2 步：读取业务 JSON 正文并注册到 Items 数据源（注意第二个参数是 JSON 正文，不是文件路径）。
        string jsonContent = await File.ReadAllTextAsync(fullDataPath, cancellationToken).ConfigureAwait(false);
        report.RegisterJsonData("Items", jsonContent);

        // 第 3 步：设置运行时标题参数并渲染为内存中的 PDF 字节。
        report.SetParameter("Caption", caption);
        RenderResult result = await report.RenderAsync(RenderFormat.Pdf, cancellationToken).ConfigureAwait(false);

        // 第 4 步：使用 CreateNew 独占写入新文件，避免意外覆盖已有文档。
        string? outputFolder = Path.GetDirectoryName(fullOutputPath);
        if (!string.IsNullOrEmpty(outputFolder))
        {
            Directory.CreateDirectory(outputFolder);
        }

        await using var fileStream = new FileStream(
            fullOutputPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None);

        await fileStream.WriteAsync(result.Content, cancellationToken).ConfigureAwait(false);
        return result.Content.Length;
    }
}
