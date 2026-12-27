using System.Globalization;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Common;

/// <summary>
/// 提供 SpreadsheetML（Excel 2003 XML）报表表格导出能力，对标 FastReport 2027.1 新报表 XML 导出。
/// </summary>
public sealed class XmlReportExporter : IReportRenderer
{
    private static readonly XNamespace Ss = "urn:schemas-microsoft-com:office:spreadsheet";
    private static readonly XNamespace Office = "urn:schemas-microsoft-com:office:office";
    private static readonly XNamespace Excel = "urn:schemas-microsoft-com:office:excel";

    /// <inheritdoc />
    public RenderFormat Format => RenderFormat.Xml;

    /// <inheritdoc />
    public Task<RenderResult> RenderAsync(RenderContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        XElement workbook = new(Ss + "Workbook",
            new XAttribute("xmlns", Ss.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "o", Office.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "x", Excel.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "ss", Ss.NamespaceName));

        XElement props = new(Office + "DocumentProperties",
            new XElement(Office + "Title", context.Title ?? "ArtsReport"));
        if (!string.IsNullOrWhiteSpace(context.Author)) props.Add(new XElement(Office + "Author", context.Author));
        if (!string.IsNullOrWhiteSpace(context.Subject)) props.Add(new XElement(Office + "Subject", context.Subject));
        workbook.Add(props);

        workbook.Add(new XElement(Ss + "Styles",
            new XElement(Ss + "Style", new XAttribute(Ss + "ID", "Default"), new XAttribute(Ss + "Name", "Normal")),
            new XElement(Ss + "Style", new XAttribute(Ss + "ID", "Bold"),
                new XElement(Ss + "Font", new XAttribute(Ss + "Bold", "1")))));

        IReadOnlyList<ReportLayoutPage> pages = context.LayoutDocument.ForOutput(context.Purpose, cancellationToken).Pages;
        if (pages.Count == 0)
        {
            workbook.Add(new XElement(Ss + "Worksheet", new XAttribute(Ss + "Name", "Page1"), new XElement(Ss + "Table")));
        }
        else
        {
            for (int pageIndex = 0; pageIndex < pages.Count; pageIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                workbook.Add(BuildWorksheet(pages[pageIndex], pageIndex + 1, cancellationToken));
            }
        }

        XDocument document = new(
            new XDeclaration("1.0", "utf-8", null),
            new XProcessingInstruction("mso-application", "progid=\"Excel.Sheet\""),
            workbook);

        using MemoryStream stream = new();
        using (StreamWriter writer = new(stream, new UTF8Encoding(false), leaveOpen: true))
        {
            document.Save(writer, SaveOptions.None);
        }

        return Task.FromResult(new RenderResult(RenderFormat.Xml, "application/xml; charset=utf-8", stream.ToArray()));
    }

    private static XElement BuildWorksheet(ReportLayoutPage page, int pageNumber, CancellationToken cancellationToken)
    {
        XElement tableElement = new(Ss + "Table");
        foreach (LayoutBand band in page.Bands)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (LayoutComponent component in Data.LayoutDataRows.Enumerate(band.Components))
            {
                if (component.Content is TableLayoutContent table)
                {
                    AppendTableRows(tableElement, table, cancellationToken);
                }
                else
                {
                    XElement? cell = CreateCellFromComponent(component);
                    if (cell is not null)
                    {
                        tableElement.Add(new XElement(Ss + "Row", cell));
                    }
                }
            }
        }

        return new XElement(Ss + "Worksheet",
            new XAttribute(Ss + "Name", $"Page{pageNumber}"),
            tableElement);
    }

    private static void AppendTableRows(XElement tableElement, TableLayoutContent table, CancellationToken cancellationToken)
    {
        HashSet<(int Row, int Col)> covered = [];
        for (int rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            TableLayoutRow row = table.Rows[rowIndex];
            cancellationToken.ThrowIfCancellationRequested();
            XElement rowElement = new(Ss + "Row");
            for (int colIndex = 0; colIndex < row.Cells.Count; colIndex++)
            {
                if (covered.Contains((rowIndex, colIndex))) continue;
                TableLayoutCell cell = row.Cells[colIndex];
                int colSpan = Math.Max(1, cell.ColumnSpan);
                int rowSpan = Math.Max(1, cell.RowSpan);
                for (int r = 0; r < rowSpan; r++)
                {
                    for (int c = 0; c < colSpan; c++)
                    {
                        if (r != 0 || c != 0) covered.Add((rowIndex + r, colIndex + c));
                    }
                }

                XElement cellElement = CreateTypedCell(cell.Text, cell.NumericValue, cell.DateTimeValue, cell.PreserveText, cell.Bold == true);
                if (colSpan > 1) cellElement.Add(new XAttribute(Ss + "MergeAcross", colSpan - 1));
                if (rowSpan > 1) cellElement.Add(new XAttribute(Ss + "MergeDown", rowSpan - 1));
                rowElement.Add(cellElement);
            }

            if (rowElement.HasElements) tableElement.Add(rowElement);
        }
    }

    private static XElement? CreateCellFromComponent(LayoutComponent component)
    {
        return component.Content switch
        {
            TextLayoutContent text => CreateTypedCell(text.Text, text.NumericValue, text.DateTimeValue, text.PreserveText, component.Bold),
            RichTextLayoutContent rich => CreateTypedCell(RichTextPlainTextConverter.ToPlainText(rich), null, null, preserveText: true, component.Bold),
            CheckBoxLayoutContent check => CreateTypedCell(check.IsChecked ? $"[x] {check.Text}".Trim() : $"[ ] {check.Text}".Trim(), null, null, preserveText: true, component.Bold),
            BarcodeLayoutContent barcode => CreateTypedCell(barcode.Value, null, null, preserveText: true, component.Bold),
            ZipCodeLayoutContent zip => CreateTypedCell(zip.Text, null, null, preserveText: true, component.Bold),
            ChartLayoutContent chart => CreateTypedCell(chart.Title, null, null, preserveText: true, component.Bold),
            _ => null,
        };
    }

    private static XElement CreateTypedCell(string text, double? numericValue, DateTime? dateTimeValue, bool preserveText, bool bold)
    {
        XElement cell = new(Ss + "Cell");
        if (bold) cell.Add(new XAttribute(Ss + "StyleID", "Bold"));

        if (!preserveText && numericValue is double num && double.IsFinite(num))
        {
            cell.Add(new XElement(Ss + "Data",
                new XAttribute(Ss + "Type", "Number"),
                num.ToString("R", CultureInfo.InvariantCulture)));
        }
        else if (!preserveText && dateTimeValue is DateTime dt)
        {
            cell.Add(new XElement(Ss + "Data",
                new XAttribute(Ss + "Type", "DateTime"),
                dt.ToString("yyyy-MM-dd'T'HH:mm:ss.fff", CultureInfo.InvariantCulture)));
        }
        else
        {
            cell.Add(new XElement(Ss + "Data",
                new XAttribute(Ss + "Type", "String"),
                text ?? string.Empty));
        }

        return cell;
    }
}
