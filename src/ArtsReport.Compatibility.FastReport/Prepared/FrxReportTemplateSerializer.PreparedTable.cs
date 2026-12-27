using System.Globalization;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    private static readonly string[] PreparedTableAttributes = ["FixedRows", "FixedColumns", "RepeatHeaders", "RepeatRowHeaders", "RepeatColumnHeaders", "PrintOnParent", "Layout", "WrappedGap", "AdjustSpannedCellsWidth",
        "ArtsReport.HeaderRowCount", "ArtsReport.HeaderColumnCount", "ArtsReport.HorizontalPagination", "ArtsReport.VerticalPagination", "ArtsReport.SplitRowSpans", "ArtsReport.TableKind"];
    private static readonly HashSet<string> PreparedAxisAttributes = new(StringComparer.Ordinal) { "Name", "Alias", "Width", "Height", "Visible", "VisibleExpression", "AutoSize", "MinWidth", "MaxWidth", "MinHeight", "MaxHeight", "CanBreak", "PageBreak", "KeepRows", "KeepColumns", "ArtsReport.AxisPagination", "ArtsReport.UnlimitedRowHeight" };

    private static void ValidatePreparedGridSize(int columns, int rows)
    {
        if (columns > 10_000 || rows > 10_000 || (long)columns * rows > 100_000) throw new InvalidDataException("FPX表格行列或物理网格超过限额。");
    }

    private static int PreparedInteger(FpxPreparedXmlNode node, string name, int fallback)
    {
        string? value = FpxValues.Text(node, name); if (value is null) return fallback;
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number <= 1_000_000 ? number : throw FpxDiagnostics.At("FPX整数属性无效：" + name, node);
    }

    /// <summary>恢复最终物理行列，复用模板网格归一化但不调用模板布局/取数；源孩子不作为已打印内容复制。</summary>
    internal static LayoutComponent RestorePreparedTable(FpxPreparedXmlNode node, double left, double top, CancellationToken cancellationToken)
    {
        FpxValues.Attributes(node, PrimitiveCommon.Value, PreparedTableAttributes.ToHashSet(StringComparer.Ordinal));
        FpxValues.Choice(node, "Border.Style", "Solid"); FpxValues.Choice(node, "Layout", Enum.GetNames<ReportTablePageOrder>());
        FpxValues.Choice(node, "ArtsReport.TableKind", nameof(TableObject), nameof(MatrixObject));
        if (node.SourcePrototype?.Elements().Any(child => child.Name.LocalName is not ("TableRow" or "TableColumn")) == true) throw FpxDiagnostics.At("FPX表格复杂源属性尚未恢复", node);
        var columns = node.Children.Where(child => child.TypeName == "TableColumn").ToArray(); var rows = node.Children.Where(child => child.TypeName == "TableRow").ToArray();
        if (columns.Length + rows.Length != node.Children.Count || node.Children.Skip(columns.Length).Any(child => child.TypeName != "TableRow")) throw FpxDiagnostics.At("FPX表格必须先列后行且不得包含其他对象", node);
        try { ValidatePreparedGridSize(columns.Length, rows.Length); } catch (InvalidDataException error) { throw FpxDiagnostics.At(error.Message, node, error); }
        TableObject core = new(); Dictionary<TableCell, TableLayoutCell> cells = [];
        foreach (var column in columns) { cancellationToken.ThrowIfCancellationRequested(); ValidatePreparedAxis(column); core.Columns.Add(new() { Width = PreparedMillimeters(FpxValues.Number(column, "Width", 66.15, true)) }); }
        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ValidatePreparedAxis(row);
            if (row.Children.Count != columns.Length || row.Children.Any(cell => cell.TypeName != "TableCell")) throw FpxDiagnostics.At("FPX表格行必须提供每个物理列的TableCell", row);
            TableRow target = new() { Height = PreparedMillimeters(FpxValues.Number(row, "Height", 18.9, true)) };
            foreach (var cell in row.Children)
            {
                cancellationToken.ThrowIfCancellationRequested();
                TableLayoutCell restored = RestorePreparedTableCell(cell);
                TableCell identity = new() { ColumnSpan = restored.ColumnSpan, RowSpan = restored.RowSpan }; target.Cells.Add(identity); cells.Add(identity, restored);
            }
            core.Rows.Add(target);
        }
        try { NormalizePhysicalTableRows(core, new XElement("TableObject")); }
        catch (ReportTemplateSerializationException error) { throw FpxDiagnostics.At("FPX表格合并网格无效", node, error); }
        XElement appearance = new("TableObject", node.Attributes.Select(pair => new XAttribute(pair.Key, pair.Value)));
        appearance.SetAttributeValue("Width", FpxValues.Text(node, "Width") ?? FpxPreparedLayoutWriter.A("Width", core.Columns.Sum(column => column.Width) * 3.78).Value);
        appearance.SetAttributeValue("Height", FpxValues.Text(node, "Height") ?? FpxPreparedLayoutWriter.A("Height", core.Rows.Sum(row => row.Height) * 3.78).Value);
        ApplyCommonProperties(core, appearance, "TableObject", 0, 0);
        // 缺省几何由最终行列确定，但显式坏值仍须交给正式公共外观校验。
        var geometry = new Dictionary<XName, string>(node.Attributes) { ["Width"] = appearance.Attribute("Width")!.Value, ["Height"] = appearance.Attribute("Height")!.Value };
        var frame = new FpxPreparedXmlNode(node.TypeName, geometry, node.Text, [], null, node.RuntimeElement);
        LayoutComponent result = CreatePreparedAppearance(frame, core, left, top); result.ComponentKind = FpxValues.Text(node, "ArtsReport.TableKind") ?? nameof(TableObject);
        if (FpxValues.Text(node, "ArtsReport.TableKind") is null)
        {
            // 原生TableBase的尺寸由行列求和；不能把矛盾外框当成列权重缩放，造成成功但错位的表格。
            double width = core.Columns.Sum(column => column.Width), height = core.Rows.Sum(row => row.Height);
            if (Math.Abs(result.Bounds.Width - width) > Math.Max(.001, width * .00001) || Math.Abs(result.Bounds.Height - height) > Math.Max(.001, height * .00001))
                throw FpxDiagnostics.At("FPX原生表格外框与最终行列尺寸矛盾，不能无损恢复", node);
        }
        TableLayoutContent content = new() { PreserveColumnWidths = true, ColumnWidths = core.Columns.Select(column => column.Width).ToList(),
            RepeatHeader = FpxValues.Boolean(node, "RepeatHeaders", false) | FpxValues.Boolean(node, "RepeatColumnHeaders", false),
            HeaderRowCount = PreparedInteger(node, "ArtsReport.HeaderRowCount", PreparedInteger(node, "FixedRows", 0)), HeaderColumnCount = PreparedInteger(node, "ArtsReport.HeaderColumnCount", PreparedInteger(node, "FixedColumns", 0)),
            HorizontalPagination = FpxValues.Boolean(node, "ArtsReport.HorizontalPagination", false), VerticalPagination = FpxValues.Boolean(node, "ArtsReport.VerticalPagination", false), SplitRowSpans = FpxValues.Boolean(node, "ArtsReport.SplitRowSpans", false),
            HorizontalPageOrder = Enum.TryParse(FpxValues.Text(node, "Layout"), true, out ReportTablePageOrder order) ? order : ReportTablePageOrder.DownThenAcross };
        for (int index = 0; index < rows.Length; index++) content.Rows.Add(new() { Height = core.Rows[index].Height, Cells = core.Rows[index].Cells.Select(cell => cells[cell]).ToList(),
            PageBreak = FpxValues.Boolean(rows[index], "PageBreak", false), KeepRows = PreparedInteger(rows[index], "KeepRows", 0) });
        if (columns.Any(column => FpxValues.Boolean(column, "ArtsReport.AxisPagination", false))) content.ColumnPagination = columns.Select(column => new TableLayoutColumn { PageBreak = FpxValues.Boolean(column, "PageBreak", false), KeepColumns = PreparedInteger(column, "KeepColumns", 0) }).ToList();
        result.Content = content; FpxSnapshotMetadata.RestoreComponent(node, result); return result;
    }

    private static void ValidatePreparedAxis(FpxPreparedXmlNode node)
    {
        FpxValues.Attributes(node, PreparedAxisAttributes);
        if (!FpxValues.Boolean(node, "Visible", true)) throw FpxDiagnostics.At("FPX隐藏表格行列尚未恢复", node);
        if (node.TypeName == "TableColumn" && (node.Children.Count != 0 || node.SourcePrototype?.HasElements == true)) throw FpxDiagnostics.At("FPX表格列不能含子对象", node);
        if (node.TypeName == "TableRow" && node.SourcePrototype?.Elements().Any(child => child.Name.LocalName != "TableCell") == true) throw FpxDiagnostics.At("FPX表格行复杂源属性尚未恢复", node);
    }
}
