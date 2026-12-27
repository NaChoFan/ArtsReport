using System.IO;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Integration;

namespace Demo.Examples.Templates;

/// <summary>
/// 示例：使用 Base64 字符串存储模板、从内存恢复并按名称修改组件样式。
/// 适用场景：将报表模板持久化到数据库字段，或在运行时以编程方式统一调整标题字体与配色。
/// </summary>
public static class TemplateStorage
{
    /// <summary>
    /// 将模板编码为 Base64 字符串模拟入库读取，按名称查找标题文本框并修改粗体和前景色，最终输出新 JSON 模板。
    /// </summary>
    /// <param name="titleForegroundHex">修改后的标题前景色十六进制色值（例如 <c>#145A78</c>）。</param>
    /// <param name="boldTitle">是否将标题文字设置为粗体。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>修改后的 <c>edited.artsreport.json</c> 模板 UTF-8 字节数组。</returns>
    /// <exception cref="InvalidDataException">当模板中不存在名为 <c>Caption</c> 的文本组件时抛出。</exception>
    public static async Task<byte[]> EditStoredTemplateAsync(
        string titleForegroundHex = "#145A78",
        bool boldTitle = true,
        CancellationToken cancellationToken = default)
    {
        // 第 1 步：加载示例模板，并编码为 Base64 字符串（可直接存入数据库 TEXT/NVARCHAR 字段）。
        using Report sourceReport = new();
        string templatePath = Path.Combine(AppContext.BaseDirectory, "templates", "sales.artsreport.json");
        await sourceReport.LoadAsync(templatePath, cancellationToken).ConfigureAwait(false);

        string base64Template = await sourceReport.SaveToStringBase64Async("sales.artsreport.json", cancellationToken)
            .ConfigureAwait(false);

        // 第 2 步：模拟从数据库读取 Base64 字符串后，直接从字符串恢复为可编辑的 Report 实例。
        using Report editableReport = await Report.FromStringAsync(
            base64Template,
            "sales.artsreport.json",
            cancellationToken).ConfigureAwait(false);

        // 第 3 步：按组件名称精准定位标题对象；找不到时显式报错，避免静默忽略修改。
        if (editableReport.FindObject("Caption") is not TextObject titleObject)
        {
            throw new InvalidDataException("模板中缺少名为 Caption 的文本组件。");
        }

        titleObject.Bold = boldTitle;
        titleObject.Foreground = titleForegroundHex;

        // 第 4 步：重新序列化为 JSON 模板正文并返回字节数组。
        string updatedJson = await editableReport.SaveToStringAsync("edited.artsreport.json", cancellationToken)
            .ConfigureAwait(false);

        return Encoding.UTF8.GetBytes(updatedJson);
    }
}
