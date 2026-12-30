using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    private ReportComponent? _selectedCellObject;

    /// <summary>解析设计器使用的毫米列宽，旧模板缺失部分使用已知列平均值。</summary>
    internal static IReadOnlyList<double> GetTableColumnWidths(TableObject table)
    {
        int columnCount = Math.Max(table.Columns.Count, table.Rows.Select(row => row.Cells.Sum(cell => Math.Max(1, cell.ColumnSpan))).DefaultIfEmpty(0).Max());
        if (columnCount == 0) return [];
        double fallback = table.Columns.Where(column => column.Width > 0 && double.IsFinite(column.Width)).Select(column => column.Width).DefaultIfEmpty(1).Average();
        double[] widths = Enumerable.Range(0, columnCount)
            .Select(index => index < table.Columns.Count && table.Columns[index].Width > 0 && double.IsFinite(table.Columns[index].Width) ? table.Columns[index].Width : fallback)
            .ToArray();
        double total = widths.Sum();
        double target = table.Width > 0 ? table.Width : total;
        return widths.Select(width => width / total * target).ToArray();
    }

    /// <summary>表格仍为页面选择，子对象只在所属的当前单元格内有效。</summary>
    internal ReportComponent? SelectedCellObject => _selectedCellObject is { } child
        && SelectedTableCell?.Components.Contains(child) == true ? child : null;

    /// <summary>从画布或单元格对象列表选择子项。先校验归属，再一次性刷新选择。</summary>
    internal void SelectCellObject(TableObject table, TableCell cell, ReportComponent? child)
    {
        if (!ContainsRuntimeComponent(Report, table) || !table.Rows.Any(row => row.Cells.Contains(cell))
            || child is not null && !cell.Components.Contains(child)) return;
        UpdateComponentSelection(table, false);
        _selectedTableCell = _selectedTableCellAnchor = cell;
        _selectedCellObject = child;
        NotifyChanged();
    }

    /// <summary>按合并区域的实际大小放置文本、条码、字段图片或复选框，保留单元格自身的正文和表达式。</summary>
    /// <param name="table">当前选择的表格。</param>
    /// <param name="cell">接收对象的单元格。</param>
    /// <param name="kind">允许嵌入的工具类型。</param>
    /// <param name="pictureField">图片字段的完整路径，不能为文件或网址。</param>
    internal void InsertCellObject(TableObject table, TableCell cell, DesignerToolKind kind, string? pictureField = null)
    {
        if (kind is not (DesignerToolKind.Text or DesignerToolKind.CheckBox or DesignerToolKind.Barcode or DesignerToolKind.Picture)
            || !CanApplyConditionDraft(Report, table, cell) || SelectedTableCells.Count != 1) return;
        if (kind == DesignerToolKind.Picture && !ValidCellPictureField(pictureField)) return;
        var (width, height) = GetCellObjectArea(table, cell);
        double side = Math.Min(5, Math.Min(width, height));
        ReportComponent child = kind switch
        {
            DesignerToolKind.CheckBox => new CheckBoxObject { Text = "", Width = side, Height = side },
            DesignerToolKind.Picture => new PictureObject
            {
                SourceKind = PictureSourceKind.DataField, Source = pictureField!.Trim(), SizeMode = PictureSizeMode.Contain,
                Width = Math.Min(24, width), Height = Math.Min(24, height),
            },
            DesignerToolKind.Barcode => new BarcodeObject { Kind = BarcodeKind.Code128, Value = "123456", Width = Math.Min(35, width), Height = Math.Min(15, height) },
            _ => new TextObject { Text = "文本", Width = Math.Min(20, width), Height = Math.Min(6, height) },
        };
        child.Name = CreateComponentName($"Cell{kind}");
        // 新增对象优先水平排列，其次换至下方。小格即使重叠，属性栏仍能逐一选择和调整。
        double after = cell.Components.Select(item => item.Left + item.Width + 1).DefaultIfEmpty().Max();
        if (after + child.Width <= width) child.Left = Math.Max(0, after);
        else child.Top = Math.Clamp(cell.Components.Select(item => item.Top + item.Height + 1).DefaultIfEmpty().Max(), 0, height - child.Height);
        UpdateTableCell(table, cell, target =>
        {
            target.Components.Add(child);
            _selectedCellObject = child;
        });
    }

    /// <summary>检查格内图片的字段来源。数据必须由报表上下文提供，不允许通过输入框指定路径或外部地址。</summary>
    /// <param name="field">含有数据源前缀的字段路径。</param>
    /// <returns>字段属于已启用的可用数据源且不含路径或表达式字符时为真。</returns>
    internal bool ValidCellPictureField(string? field)
    {
        string value = field?.Trim() ?? "";
        var source = ReportFieldReference.FindSource(value, Report.DataSources.Where(item => item.Enabled), item => item.Name);
        if (source is not null && value[(source.Name.Length + 1)..].Split('.').All(part => part.Length > 0
            && part.All(c => char.IsLetterOrDigit(c) || c == '_'))) return true;
        SetError("请先添加数据源，再填写完整图片字段，例如 Data1.Photo。");
        return false;
    }

    /// <summary>计算当前设计格的毫米边界，合并区域以参与的实际行列尺寸为准。</summary>
    /// <param name="table">当前选择的表格。</param>
    /// <param name="cell">当前有效的单元格。</param>
    /// <returns>相对于单元格原点可使用的宽度与高度。</returns>
    private static (double Width, double Height) GetCellObjectArea(TableObject table, TableCell cell)
    {
        var placement = BuildTableCellPlacements(table).Single(item => item.Cell == cell);
        double width = GetTableColumnWidths(table).Skip(placement.Column).Take(placement.ColumnSpan).Sum();
        double height = table.Rows.Skip(placement.Row).Take(placement.RowSpan).Sum(row => row.Height);
        return (Math.Max(1, width), Math.Max(1, height));
    }

    /// <summary>仅修改仍选中的真实对象，阻断旧属性面板在撤销、换格或切换文档后的迟到回调。</summary>
    internal void EditCellObject(ReportComponent child, Action edit)
    {
        if (SelectedComponent is not TableObject table || SelectedTableCell is not { } cell
            || SelectedCellObject != child || !CanApplyConditionDraft(Report, table, cell)) return;
        UpdateTableCell(table, cell, _ => edit());
    }

    /// <summary>删除子项后停留在所属单元格，不影响正文或同级对象。</summary>
    internal void RemoveCellObject(ReportComponent child)
    {
        if (child.IsLocked || SelectedTableCell is not { } cell) return;
        EditCellObject(child, () =>
        {
            cell.Components.Remove(child);
            _selectedCellObject = null;
        });
    }
}
