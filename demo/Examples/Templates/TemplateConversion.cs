using System.IO;
using ArtsReport.Integration;

namespace Demo.Examples.Templates;

/// <summary>
/// 示例：将 FastReport (.frx) 模板无损转换为 ArtsReport XML 模板并往返校验。
/// 适用场景：存量 FastReport 模板批量迁移至 ArtsReport 统一模型。
/// </summary>
public static class TemplateConversion
{
    /// <summary>
    /// 读取指定路径的 <c>.frx</c> 模板，将其序列化为 <c>.artsreport.xml</c> 字节数组，并重新加载校验数据源完整性。
    /// </summary>
    /// <param name="frxTemplatePath">源 FastReport 模板绝对路径；为空时默认读取随程序附带的 <c>templates/sales.frx</c>。</param>
    /// <param name="expectedDataSourceName">转换后需要核验的数据源名称，默认核验 <c>Items</c>。</param>
    /// <param name="cancellationToken">取消令牌；取消时立即中止加载或序列化，不返回不完整结果。</param>
    /// <returns>转换完成且已通过往返校验的 <c>.artsreport.xml</c> 文件 UTF-8 字节数组。</returns>
    /// <exception cref="InvalidDataException">当转换后的模板缺失预期数据源时抛出。</exception>
    public static async Task<byte[]> ConvertFrxToXmlAsync(
        string? frxTemplatePath = null,
        string expectedDataSourceName = "Items",
        CancellationToken cancellationToken = default)
    {
        // 第 1 步：确定源 FRX 文件路径，通过 Report.FromFileAsync 自动按扩展名识别并严格导入。
        string sourcePath = string.IsNullOrWhiteSpace(frxTemplatePath)
            ? Path.Combine(AppContext.BaseDirectory, "templates", "sales.frx")
            : frxTemplatePath;

        using Report report = await Report.FromFileAsync(sourcePath, cancellationToken).ConfigureAwait(false);

        // 第 2 步：保存到内存流。目标文件名的扩展名（.artsreport.xml）决定输出序列化格式；只保存模板结构，不含运行数据。
        using var xmlStream = new MemoryStream();
        await report.SaveAsync(xmlStream, "converted.artsreport.xml", cancellationToken).ConfigureAwait(false);

        // 第 3 步：重置流位置到开头并重新加载，验证转换后的 XML 模板能够被产品引擎正常读回。
        xmlStream.Position = 0;
        using Report reloaded = await Report.FromStreamAsync(xmlStream, "converted.artsreport.xml", cancellationToken)
            .ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(expectedDataSourceName)
            && reloaded.GetDataSource(expectedDataSourceName) is null)
        {
            throw new InvalidDataException($"转换后的 XML 模板缺少预期数据源“{expectedDataSourceName}”。");
        }

        // 第 4 步：返回可直接落盘或入库的 XML 模板字节。
        return xmlStream.ToArray();
    }
}
