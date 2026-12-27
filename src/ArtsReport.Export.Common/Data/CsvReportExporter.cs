using System.Globalization;
using System.Text;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Common;

/// <summary>将报表布局中的表格和可读组件导出为 UTF-8 CSV。</summary>
public sealed class CsvReportExporter : IReportRenderer
{
    /// <inheritdoc />
    public RenderFormat Format => RenderFormat.Csv;

    /// <inheritdoc />
    public Task<RenderResult> RenderAsync(RenderContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(context);
        var pages = context.LayoutDocument.ForOutput(context.Purpose, cancellationToken).Pages;
        StringBuilder builder = new();
        for (int pageIndex = 0; pageIndex < pages.Count; pageIndex++)
        {
            if (pageIndex > 0) builder.AppendLine();
            AppendPage(builder, pages[pageIndex]);
        }
        byte[] preamble = Encoding.UTF8.GetPreamble();
        byte[] body = Encoding.UTF8.GetBytes(builder.ToString());
        byte[] content = new byte[preamble.Length + body.Length];
        Buffer.BlockCopy(preamble, 0, content, 0, preamble.Length);
        Buffer.BlockCopy(body, 0, content, preamble.Length, body.Length);
        return Task.FromResult(new RenderResult(RenderFormat.Csv, "text/csv; charset=utf-8", content));
    }

    private static void AppendPage(StringBuilder builder, ReportLayoutPage page)
    {
        foreach (LayoutBand band in page.Bands)
        {
            foreach (LayoutComponent component in Data.LayoutDataRows.Enumerate(band.Components))
            {
                if (component.Content is TableLayoutContent table) AppendTable(builder, table);
                else if (TryGetText(component.Content, out string? text)) builder.AppendLine(Escape(text));
            }
        }
    }

    private static void AppendTable(StringBuilder builder, TableLayoutContent table)
    {
        foreach (TableLayoutRow row in table.Rows) builder.AppendLine(string.Join(',', row.Cells.Select(cell => Escape(cell.Text))));
    }

    /// <summary>取得组件可读值。仅 CSV 沿用图片来源，其余输出在调用前排除图片。</summary>
    /// <param name="content">已求值的叶组件内容。</param>
    /// <param name="text">适用于数据导出的单个显示值。</param>
    /// <returns>是否有非空的文字表示。</returns>
    internal static bool TryGetText(object? content, out string text)
    {
        text = content switch
        {
            TextLayoutContent item => item.Text,
            CheckBoxLayoutContent item => $"{(item.IsChecked ? "是" : "否")} {item.Text}",
            RichTextLayoutContent item => RichTextPlainTextConverter.ToPlainText(item),
            BarcodeLayoutContent item => item.Value,
            ChartLayoutContent item => item.Title,
            PictureLayoutContent item => item.Source,
            _ => string.Empty,
        };
        return !string.IsNullOrWhiteSpace(text);
    }

    private static string StripHtml(string value) => System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(value, "<[^>]+>", string.Empty));

    private static string Escape(string? value)
    {
        string text = value ?? string.Empty;
        return text.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : text;
    }
}
