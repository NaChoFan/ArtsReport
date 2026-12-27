using System.Globalization;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Word;

/// <summary>
/// 提供标准 RTF 1.6 富文本文档导出能力，支持 Unicode 中文、字体/对齐、原生表格与分页。
/// </summary>
public sealed class RtfReportExporter : IReportRenderer
{
    private const double TwipsPerMillimeter = 1440.0 / 25.4;

    /// <inheritdoc />
    public RenderFormat Format => RenderFormat.Rtf;

    /// <inheritdoc />
    public Task<RenderResult> RenderAsync(RenderContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        StringBuilder sb = new();
        var pages = context.LayoutDocument.ForOutput(context.Purpose, cancellationToken).Pages;
        double firstWidthMm = pages.FirstOrDefault()?.Width is > 0 ? pages[0].Width : 210;
        double firstHeightMm = pages.FirstOrDefault()?.Height is > 0 ? pages[0].Height : 297;

        sb.Append(@"{\rtf1\ansi\ansicpg65001\deff0");
        sb.Append(@"{\fonttbl{\f0\fnil\fcharset134 Microsoft YaHei;}{\f1\fswiss\fcharset0 Arial;}}");
        sb.Append(@"{\colortbl;\red0\green0\blue0;\red87\green96\blue106;}");
        sb.Append($@"\paperw{ToTwips(firstWidthMm)}\paperh{ToTwips(firstHeightMm)}\margl567\margr567\margt567\margb567 ");

        for (int pageIndex = 0; pageIndex < pages.Count; pageIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (pageIndex > 0) sb.Append(@"\page ");

            ReportLayoutPage page = pages[pageIndex];
            foreach (LayoutBand band in page.Bands)
            {
                List<LayoutComponent> components = band.Components
                    .Where(c => c.IsVisible)
                    .OrderBy(c => c.Bounds.Top)
                    .ThenBy(c => c.Bounds.Left)
                    .ToList();

                foreach (LayoutComponent component in components)
                {
                    AppendComponent(sb, component, cancellationToken);
                }
            }
        }

        sb.Append('}');
        byte[] content = Encoding.ASCII.GetBytes(sb.ToString());
        return Task.FromResult(new RenderResult(RenderFormat.Rtf, "application/rtf", content));
    }

    private static void AppendComponent(StringBuilder sb, LayoutComponent component, CancellationToken cancellationToken)
    {
        switch (component.Content)
        {
            case TableLayoutContent table:
                AppendTable(sb, component, table, cancellationToken);
                break;
            case TextLayoutContent text:
                AppendParagraph(sb, text.Text, component, text.HorizontalAlignment);
                break;
            case RichTextLayoutContent rich:
                AppendParagraph(sb, RichTextPlainTextConverter.ToPlainText(rich), component, TextHorizontalAlignment.Left);
                break;
            case CheckBoxLayoutContent check:
                string checkText = (check.IsChecked ? "[x] " : "[ ] ") + check.Text;
                AppendParagraph(sb, checkText.Trim(), component, TextHorizontalAlignment.Left);
                break;
            case BarcodeLayoutContent barcode:
                AppendParagraph(sb, barcode.Value, component, TextHorizontalAlignment.Center);
                break;
            case ZipCodeLayoutContent zip:
                AppendParagraph(sb, zip.Text, component, TextHorizontalAlignment.Left);
                break;
            case ContainerLayoutContent or SubreportLayoutContent:
                foreach (LayoutComponent child in component.GetChildren())
                {
                    AppendComponent(sb, child, cancellationToken);
                }
                break;
        }
    }

    private static void AppendParagraph(StringBuilder sb, string text, LayoutComponent style, TextHorizontalAlignment alignment)
    {
        string alignToken = alignment switch
        {
            TextHorizontalAlignment.Center => @"\qc",
            TextHorizontalAlignment.Right => @"\qr",
            _ => @"\ql",
        };
        int halfPoints = Math.Clamp((int)Math.Round((style.FontSize ?? 10) * 2), 12, 144);
        sb.Append($@"\pard{alignToken}\f0\fs{halfPoints}");
        if (style.Bold) sb.Append(@"\b");
        if (style.Italic) sb.Append(@"\i");
        sb.Append(' ');
        AppendEscapedRtfText(sb, text);
        if (style.Bold) sb.Append(@"\b0");
        if (style.Italic) sb.Append(@"\i0");
        sb.Append(@"\par ");
    }

    private static void AppendTable(StringBuilder sb, LayoutComponent component, TableLayoutContent table, CancellationToken cancellationToken)
    {
        IReadOnlyList<double> widths = table.ResolveColumnWidths(component.Bounds.Width);
        foreach (TableLayoutRow row in table.Rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            sb.Append(@"\trowd\trgaph108");
            int cursor = 0;
            for (int col = 0; col < row.Cells.Count; col++)
            {
                double wMm = col < widths.Count ? widths[col] : 25;
                cursor += Math.Max(300, ToTwips(wMm));
                sb.Append($@"\clbrdrt\brdrs\clbrdrl\brdrs\clbrdrb\brdrs\clbrdrr\brdrs\cellx{cursor}");
            }

            foreach (TableLayoutCell cell in row.Cells)
            {
                int halfPoints = Math.Clamp((int)Math.Round((cell.FontSize ?? component.FontSize ?? 10) * 2), 12, 144);
                sb.Append($@"\pard\intbl\f0\fs{halfPoints}");
                if (cell.Bold == true) sb.Append(@"\b");
                if (cell.Italic == true) sb.Append(@"\i");
                sb.Append(' ');
                AppendEscapedRtfText(sb, cell.Text);
                if (cell.Bold == true) sb.Append(@"\b0");
                if (cell.Italic == true) sb.Append(@"\i0");
                sb.Append(@"\cell ");
            }

            sb.Append(@"\row ");
        }
    }

    private static void AppendEscapedRtfText(StringBuilder sb, string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        foreach (char ch in text)
        {
            if (ch == '\\') sb.Append(@"\\");
            else if (ch == '{') sb.Append(@"\{");
            else if (ch == '}') sb.Append(@"\}");
            else if (ch == '\n') sb.Append(@"\line ");
            else if (ch == '\r') continue;
            else if (ch >= 0x20 && ch <= 0x7E) sb.Append(ch);
            else
            {
                short signedCode = unchecked((short)ch);
                sb.Append($@"\u{signedCode.ToString(CultureInfo.InvariantCulture)}?");
            }
        }
    }

    private static int ToTwips(double millimeters) => Math.Max(1, (int)Math.Round(millimeters * TwipsPerMillimeter));
}
