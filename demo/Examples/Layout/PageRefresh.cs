using System.IO;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace Demo.Examples.Layout;

/// <summary>
/// 示例：使用 <c>RefreshAsync</c> 刷新已排版页面，再通过 <c>PrepareAsync(append: true)</c> 将多张单据合并为一份 PDF。
/// 适用场景：批量连续打印多张不同客户的发货单，合并导出为一个 PDF 文件。
/// </summary>
public static class PageRefresh
{
    /// <summary>
    /// 先准备旧订单并用 <c>RefreshAsync</c> 覆盖更正，再以追加模式合并第二张订单，输出合并后的两页 PDF。
    /// </summary>
    /// <param name="firstOrderCaption">更正后的第一张单据标题。</param>
    /// <param name="secondOrderCaption">追加合并的第二张单据标题。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>包含两张单据的合并 PDF 字节数组。</returns>
    public static async Task<byte[]> RefreshAndAppendPagesAsync(
        string firstOrderCaption = "第一单 · 已更正",
        string secondOrderCaption = "第二单 · 合并追加",
        CancellationToken cancellationToken = default)
    {
        // 第 1 步：加载模板并准备初始订单。
        using Report report = new();
        string templatePath = Path.Combine(AppContext.BaseDirectory, "templates", "sales.artsreport.json");
        await report.LoadAsync(templatePath, cancellationToken).ConfigureAwait(false);

        report.SetParameter("Caption", "初始草稿单");
        report.RegisterJsonData("Items", """[{"Name":"旧商品","Quantity":1,"Price":10,"Amount":10}]""");
        await report.PrepareAsync(cancellationToken).ConfigureAwait(false);

        // 第 2 步：更新参数与数据后调用 RefreshAsync，用最新结果直接替换旧的准备缓存。
        report.SetParameter("Caption", firstOrderCaption);
        report.RegisterJsonData("Items", """[{"Name":"笔记本","Quantity":2,"Price":15,"Amount":30}]""");
        await report.RefreshAsync(cancellationToken).ConfigureAwait(false);

        // 第 3 步：更新为第二张单据的数据，传入 append: true 将新页面追加到既有页面之后。
        report.SetParameter("Caption", secondOrderCaption);
        report.RegisterJsonData("Items", """[{"Name":"签字笔","Quantity":3,"Price":4,"Amount":12}]""");
        await report.PrepareAsync(append: true, cancellationToken: cancellationToken).ConfigureAwait(false);

        // 第 4 步：从合并后的准备结果统一导出 PDF（包含两页）。
        RenderResult result = await report.RenderPreparedAsync(RenderFormat.Pdf, cancellationToken)
            .ConfigureAwait(false);

        return result.Content;
    }
}
