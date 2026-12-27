using System.IO;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace Demo.Examples.Layout;

/// <summary>
/// 示例：使用 <see cref="PrintContinuation"/> 与 <c>PrepareContinuationAsync</c> 实现旧纸断打/续打。
/// 适用场景：医院医嘱单、财务明细账等已在同一张纸上打印了前 N 行，后续只补打新增行并保护已印区域不重墨。
/// </summary>
public static class ContinuationPrint
{
    /// <summary>
    /// 跳过已打印的前若干条明细，从指定纸面行号对应位置起印剩余记录，并输出续打首张纸的 PNG 预览图。
    /// </summary>
    /// <param name="totalRows">全量明细总条数（例如 20 条）。</param>
    /// <param name="skipRows">已经打印过的明细条数（例如已印 8 条，则本次从第 9 条起印）。</param>
    /// <param name="startRow">本次在旧纸上的起印行号（从 1 开始，例如第 9 行）。</param>
    /// <param name="topMillimeters">纸张顶边到第 1 行明细起点的物理距离（毫米）。</param>
    /// <param name="rowHeightMillimeters">纸面上相邻两行的物理行距（毫米），仅用于计算起印定位。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>断打首张纸的 PNG 图像字节数组（起印线上方保持纯白无墨保护区）。</returns>
    public static async Task<byte[]> RenderContinuationPageAsync(
        int totalRows = 20,
        int skipRows = 8,
        int startRow = 9,
        double topMillimeters = 42,
        double rowHeightMillimeters = 12,
        CancellationToken cancellationToken = default)
    {
        // 第 1 步：加载可编辑模板并注册全量明细数据（断打需要可编辑模板与明细数据重新计算范围）。
        using Report report = new();
        string templatePath = Path.Combine(AppContext.BaseDirectory, "templates", "sales.artsreport.json");
        await report.LoadAsync(templatePath, cancellationToken).ConfigureAwait(false);

        var allRows = Enumerable.Range(1, totalRows).Select(index => new
        {
            Name = $"医嘱/明细第 {index:D2} 条",
            Quantity = 1,
            Price = index * 10m,
            Amount = index * 10m
        });
        report.RegisterData(allRows, "Items");
        report.SetParameter("Caption", "旧纸续打示例");

        // 第 2 步：构造本次断打定位参数（仅作用于当前作业，不会写回模板文件）。
        var continuation = new PrintContinuation
        {
            SkipRows = skipRows,
            StartRow = startRow,
            TopMillimeters = topMillimeters,
            RowHeightMillimeters = rowHeightMillimeters
        };

        // 第 3 步：生成独立断打布局（首张纸省略起印线上方的标题和页眉，保护已印区域）。
        ReportLayoutDocument continuationLayout = await report
            .PrepareContinuationAsync(continuation, cancellationToken)
            .ConfigureAwait(false);

        // 第 4 步：将断打首张纸渲染为 PNG 预览，便于核对起印线位置与上方空白保护区。
        return await report
            .RenderPageAsync(continuationLayout, pageIndex: 0, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }
}
