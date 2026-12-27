using System.IO;
using ArtsReport.Export.Pdf;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace Demo.Examples.Export;

/// <summary>
/// 示例：使用 <see cref="PdfExportOptions"/> 导出带打开密码、管理密码与阅读器权限控制的加密 PDF。
/// 安全提醒：示例中默认密码 <c>demo</c> 仅用于演示，生产环境请由业务系统动态生成强口令。
/// </summary>
public static class PdfAccess
{
    /// <summary>
    /// 准备销售发货单并应用 ISO 32000-1 密码与权限选项导出加密 PDF。
    /// </summary>
    /// <param name="userPassword">用户打开 PDF 时需要输入的口令（演示默认值为 <c>demo</c>）。</param>
    /// <param name="ownerPassword">文档所有者/管理口令（演示默认值为 <c>demo-owner</c>）。</param>
    /// <param name="allowPrint">是否允许 PDF 阅读器打印该文档。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>已加密的 PDF 文件字节数组。</returns>
    public static async Task<byte[]> ExportPasswordProtectedPdfAsync(
        string userPassword = "demo",
        string ownerPassword = "demo-owner",
        bool allowPrint = true,
        CancellationToken cancellationToken = default)
    {
        // 第 1 步：加载模板、绑定数据并完成排版准备。
        using Report report = new();
        string templatePath = Path.Combine(AppContext.BaseDirectory, "templates", "sales.artsreport.json");
        await report.LoadAsync(templatePath, cancellationToken).ConfigureAwait(false);

        report.SetParameter("Caption", "加密保护发货单（演示用）");
        report.RegisterJsonData("Items", """[{"Name":"保密文件夹","Quantity":1,"Price":20,"Amount":20}]""");
        await report.PrepareAsync(cancellationToken).ConfigureAwait(false);

        // 第 2 步：构造 PdfExportOptions，分别指定用户打开密码、管理密码和权限位。
        var options = new PdfExportOptions
        {
            UserPassword = userPassword,
            OwnerPassword = ownerPassword,
            Permissions = allowPrint ? PdfPermissions.AllowPrint : PdfPermissions.None
        };

        // 第 3 步：基于已排版快照导出加密 PDF。
        RenderResult result = await report
            .RenderPreparedAsync(RenderFormat.Pdf, options, cancellationToken)
            .ConfigureAwait(false);

        return result.Content;
    }
}
