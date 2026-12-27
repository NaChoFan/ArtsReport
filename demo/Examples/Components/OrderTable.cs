using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace Demo.Examples.Components;

/// <summary>
/// 示例：使用带合并表头的静态表格（<see cref="TableObject"/>）并在下方嵌入内联签收回执子报表（<see cref="SubreportObject"/>）。
/// 适用场景：出库单、检验单等“固定表格 + 可独立维护回执区域”的组合单据。
/// </summary>
public static class OrderTable
{
    /// <summary>
    /// 构建两列合并表头表格与内联子报表并渲染为 HTML。
    /// </summary>
    /// <param name="orderTitle">表格首行合并单元格的标题文本（例如“发货单”）。</param>
    /// <param name="quantity">示例商品“笔记本”的发货件数。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>包含合并表头表格及底部签收回执的 HTML 字节数组。</returns>
    public static async Task<byte[]> BuildOrderWithReceiptAsync(
        string orderTitle = "发货单",
        int quantity = 2,
        CancellationToken cancellationToken = default)
    {
        // 第 1 步：创建空白文档并构建两列静态表格。
        using Report report = new();
        report.Clear();

        var orderTable = new TableObject
        {
            Name = "OrderSummaryTable",
            Width = 160,
            Height = 30,
            Columns =
            [
                new TableColumn { Width = 100 },
                new TableColumn { Width = 60 }
            ],
            Rows =
            [
                // 第 1 行：首格横向跨 2 列（ColumnSpan = 2），第 2 格保留空占位对象以维持网格结构。
                new TableRow
                {
                    Height = 10,
                    Cells =
                    [
                        new TableCell
                        {
                            Text = orderTitle,
                            ColumnSpan = 2,
                            Background = "#DCEFF4",
                            Bold = true
                        },
                        new TableCell()
                    ]
                },
                new TableRow
                {
                    Height = 10,
                    Cells =
                    [
                        new TableCell { Text = "商品" },
                        new TableCell { Text = "件数" }
                    ]
                },
                new TableRow
                {
                    Height = 10,
                    Cells =
                    [
                        new TableCell { Text = "笔记本" },
                        new TableCell { Text = quantity.ToString(System.Globalization.CultureInfo.InvariantCulture) }
                    ]
                }
            ]
        };

        // 第 2 步：构建内联子报表对象，作为独立子文档嵌入主报表底部（无需读取额外磁盘文件）。
        var receiptBand = new ReportBand
        {
            Name = "ReceiptTitleBand",
            Kind = ReportBandKind.ReportTitle,
            Height = 12,
            Components =
            [
                new TextObject
                {
                    Name = "SignLine",
                    Text = "签收人 ____________     签收日期 ____________",
                    Width = 155,
                    Height = 10
                }
            ]
        };

        var receiptSubreport = new SubreportObject
        {
            Name = "ReceiptSubreport",
            Top = 40,
            Width = 160,
            Height = 20,
            InlineReport = new ReportDocument
            {
                Name = "签收回执",
                Pages = [new ReportPage { Bands = [receiptBand] }]
            }
        };

        // 第 3 步：将表格和子报表加入页面并渲染。
        report.Document.Pages.Add(new ReportPage
        {
            Bands =
            [
                new ReportBand
                {
                    Name = "ContentBand",
                    Kind = ReportBandKind.ReportTitle,
                    Height = 65,
                    Components = [orderTable, receiptSubreport]
                }
            ]
        });

        RenderResult result = await report.RenderAsync(RenderFormat.Html, cancellationToken).ConfigureAwait(false);
        return result.Content;
    }
}
