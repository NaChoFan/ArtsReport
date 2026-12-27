using System.Text.Json;
using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>
/// 提供设计器组件多选、网格吸附、批量对齐和等距分布能力。
/// </summary>
public sealed partial class DesignerState
{
    private readonly List<string> _componentClipboard = [];
    private TableCellClipboard? _tableCellClipboard;
    private int _pasteSequence;
    private TableCell? _selectedTableCell;
    private TableCell? _selectedTableCellAnchor;

    /// <summary>获取当前表格中选中的单元格；组件或结构变化后无效引用自动视为未选择。</summary>
    public TableCell? SelectedTableCell => SelectedComponent is TableObject table
        && _selectedTableCell is not null
        && table.Rows.Any(row => row.Cells.Contains(_selectedTableCell))
            ? _selectedTableCell
            : null;

    /// <summary>获取当前单元格所在的零基行索引；未选择单元格时返回 -1。</summary>
    public int SelectedTableRowIndex => SelectedComponent is TableObject table && SelectedTableCell is TableCell cell
        ? BuildTableCellPlacements(table).FirstOrDefault(item => ReferenceEquals(item.Cell, cell))?.Row ?? -1
        : -1;

    /// <summary>获取当前单元格在所属行中的零基列索引；未选择单元格时返回 -1。</summary>
    public int SelectedTableColumnIndex => SelectedComponent is TableObject table && SelectedTableCell is TableCell cell
        ? BuildTableCellPlacements(table).FirstOrDefault(item => ReferenceEquals(item.Cell, cell))?.Column ?? -1
        : -1;

    /// <summary>获取当前逻辑矩形范围内的全部表格单元格；普通单选时集合只包含当前格。</summary>
    public IReadOnlyList<TableCell> SelectedTableCells
    {
        get
        {
            if (SelectedComponent is not TableObject table || SelectedTableCell is not TableCell current) return [];
            List<TableCellPlacement> placements = BuildTableCellPlacements(table);
            TableCell anchor = placements.Any(item => ReferenceEquals(item.Cell, _selectedTableCellAnchor))
                ? _selectedTableCellAnchor!
                : current;
            TableSelectionRange range = ResolveTableSelectionRange(placements, anchor, current);
            return placements.Where(item => Intersects(item, range)).Select(item => item.Cell).ToArray();
        }
    }

    /// <summary>获取当前矩形选择是否可以合并为一个单元格。</summary>
    public bool CanMergeSelectedTableCells => TryResolveMergeSelection(out _, out _, out _);

    /// <summary>获取当前格是否为可拆分的跨行或跨列单元格。</summary>
    public bool CanSplitSelectedTableCell => SelectedTableCell is { RowSpan: > 1 } or { ColumnSpan: > 1 };

    /// <summary>获取当前选择是否可执行统一剪切命令。</summary>
    public bool CanCutSelection => SelectedCellObject is null && (SelectedTableCell is not null || CanCutSelectedComponents);

    /// <summary>获取当前选择是否可执行统一复制命令。</summary>
    public bool CanCopySelection => SelectedCellObject is null && (SelectedTableCell is not null || _selectedComponents.Count > 0);

    /// <summary>获取当前目标是否可接收当前类型的内部剪贴板。</summary>
    public bool CanPasteSelection => SelectedCellObject is null && (SelectedTableCell is not null ? _tableCellClipboard is not null : CanPasteComponents);

    /// <summary>删除命令跟随当前编辑层级。位置已锁定的组件仍允许编辑单元格内容。</summary>
    internal bool CanDeleteSelection => SelectedCellObject is { } child ? !child.IsLocked : SelectedTableCell is not null || CanCutSelectedComponents;

    /// <summary>仅清空选区内的正文和表达式。即使所选内容已空，也不能继续删除整张表。</summary>
    internal void DeleteSelection()
    {
        if (SelectedCellObject is { } child)
        {
            RemoveCellObject(child);
            return;
        }
        if (SelectedTableCell is not null)
        {
            ClearSelectedTableCellContent();
            return;
        }

        DeleteSelectedComponent();
    }

    /// <summary>判断指定单元格是否属于当前表格矩形选择。</summary>
    /// <param name="cell">待判断的单元格。</param>
    public bool IsTableCellSelected(TableCell cell)
    {
        ArgumentNullException.ThrowIfNull(cell);
        return SelectedTableCells.Contains(cell);
    }
    /// <summary>
    /// 更新组件及其所属页面和报表带。调用方补齐格内选择后再统一通知，避免先显示一次整表属性。
    /// </summary>
    /// <param name="component">作为主选项或要取消选中的组件。</param>
    /// <param name="extendSelection">是否保留其他已选对象，并切换当前对象的选中状态。</param>
    private void UpdateComponentSelection(ReportComponent component, bool extendSelection)
    {
        ArgumentNullException.ThrowIfNull(component);
        _selectedCellObject = null;
        _selectedTableCell = null;
        _selectedTableCellAnchor = null;
        ReportBand? ownerBand = Report.Pages.SelectMany(page => page.Bands).FirstOrDefault(band => ContainsComponent(band.Components, component));
        if (ownerBand is not null)
        {
            SelectedPage = Report.Pages.First(page => page.Bands.Contains(ownerBand));
            SelectedBand = ownerBand;
        }
        if (!extendSelection)
        {
            _selectedComponents.Clear();
        }

        if (extendSelection && _selectedComponents.Remove(component))
        {
            SelectedComponent = _selectedComponents.LastOrDefault();
            return;
        }

        if (!_selectedComponents.Contains(component))
        {
            _selectedComponents.Add(component);
        }

        SelectedComponent = component;
    }

    /// <summary>
    /// 重置多选集合，并可指定唯一选中的组件。
    /// </summary>
    private void ResetComponentSelection(ReportComponent? component = null)
    {
        _selectedCellObject = null;
        if (component is not TableObject)
        {
            _selectedTableCell = null;
            _selectedTableCellAnchor = null;
        }
        _selectedComponents.Clear();
        if (component is not null)
        {
            _selectedComponents.Add(component);
        }
    }

    /// <summary>
    /// 将数值吸附到最近的网格线。
    /// </summary>
    private double SnapToGrid(double value) => Math.Round(value / GridSize, MidpointRounding.AwayFromZero) * GridSize;

    /// <summary>
    /// 选择与指定矩形相交的组件，用于画布拖拽框选。
    /// </summary>
    /// <param name="band">框选所在的报表带。</param>
    /// <param name="left">选择矩形左侧位置，单位为毫米。</param>
    /// <param name="top">选择矩形顶部位置，单位为毫米。</param>
    /// <param name="width">选择矩形宽度，单位为毫米。</param>
    /// <param name="height">选择矩形高度，单位为毫米。</param>
    /// <param name="extendSelection">是否保留其他报表带或本报表带中已有的选择。</param>
    public void SelectComponentsInRectangle(ReportBand band, double left, double top, double width, double height, bool extendSelection)
    {
        ArgumentNullException.ThrowIfNull(band);
        SelectComponentsInRectangleCore(band, band.Components, left, top, width, height, extendSelection);
    }

    /// <summary>
    /// 选择与指定矩形相交的容器直接子组件；矩形坐标相对于该容器左上角。
    /// </summary>
    /// <param name="band">容器所属的报表带。</param>
    /// <param name="container">框选所在的直接父容器。</param>
    /// <param name="left">选择矩形左侧位置，单位为毫米。</param>
    /// <param name="top">选择矩形顶部位置，单位为毫米。</param>
    /// <param name="width">选择矩形宽度，单位为毫米。</param>
    /// <param name="height">选择矩形高度，单位为毫米。</param>
    /// <param name="extendSelection">是否保留已有选择。</param>
    public void SelectComponentsInRectangle(ReportBand band, ContainerObject container, double left, double top, double width, double height, bool extendSelection)
    {
        ArgumentNullException.ThrowIfNull(band);
        ArgumentNullException.ThrowIfNull(container);
        if (!ContainsComponent(band.Components, container))
            throw new ArgumentException("框选容器不属于指定 Band。", nameof(container));
        SelectComponentsInRectangleCore(band, container.Components, left, top, width, height, extendSelection);
    }

    /// <summary>在给定直接父集合中执行矩形相交测试，统一顶层 Band 与容器框选语义。</summary>
    private void SelectComponentsInRectangleCore(ReportBand band, IReadOnlyList<ReportComponent> candidates, double left, double top, double width, double height, bool extendSelection)
    {

        // 用户可以向任意方向拖动，因此先将负宽高规范化成左上角和正尺寸。
        double normalizedLeft = width >= 0 ? left : left + width;
        double normalizedTop = height >= 0 ? top : top + height;
        double normalizedRight = normalizedLeft + Math.Abs(width);
        double normalizedBottom = normalizedTop + Math.Abs(height);

        if (!extendSelection)
        {
            _selectedComponents.Clear();
        }

        foreach (ReportComponent component in candidates)
        {
            var box = DesignerLineGeometry.Bounds(component);
            bool intersects = box.Left < normalizedRight && box.Right > normalizedLeft
                && box.Top < normalizedBottom && box.Bottom > normalizedTop;
            if (intersects && !_selectedComponents.Contains(component))
            {
                _selectedComponents.Add(component);
            }
        }

        SelectedComponent = _selectedComponents.LastOrDefault();
        SelectedBand = band;
        NotifyChanged();
    }
    /// <summary>更新组件的设计期锁定或静态可见状态，并创建一次撤销快照。</summary>
    /// <param name="component">目标组件。</param>
    /// <param name="isLocked">新的锁定状态；为空时保持不变。</param>
    /// <param name="isVisible">新的静态可见状态；为空时保持不变。</param>
    public void UpdateComponentProtection(ReportComponent component, bool? isLocked = null, bool? isVisible = null)
    {
        ArgumentNullException.ThrowIfNull(component);
        bool nextLocked = isLocked ?? component.IsLocked;
        bool nextVisible = isVisible ?? component.IsVisible;
        if (nextLocked == component.IsLocked && nextVisible == component.IsVisible) return;
        CaptureEditSnapshot();
        component.IsLocked = nextLocked;
        component.IsVisible = nextVisible;
        MarkChanged();
    }

    /// <summary>查找组件的直接父容器；顶级 Band 组件返回空。</summary>
    /// <param name="component">待查找的组件。</param>
    public ContainerObject? FindOwningContainer(ReportComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);
        foreach (ContainerObject container in Report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).OfType<ContainerObject>())
        {
            ContainerObject? owner = FindOwningContainer(container, component);
            if (owner is not null) return owner;
        }
        return null;
    }

    /// <summary>获取组件从最外层容器到自身的层级路径；顶级 Band 组件只返回自身。</summary>
    /// <param name="component">待解析的组件。</param>
    /// <returns>按外到内顺序排列的容器和目标组件。</returns>
    public IReadOnlyList<ReportComponent> GetComponentHierarchy(ReportComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);
        foreach (ReportBand band in Report.Pages.SelectMany(page => page.Bands))
        {
            List<ReportComponent> path = [];
            if (TryBuildComponentHierarchy(band.Components, component, path)) return path;
        }
        return [];
    }

    /// <summary>获取组件相对于所属 Band 的绝对偏移，结果累计全部祖先容器的局部坐标。</summary>
    /// <param name="component">待换算的组件。</param>
    /// <returns>相对所属 Band 的左、顶坐标；组件不在当前报表时返回其自身坐标。</returns>
    public (double Left, double Top) GetComponentOffsetWithinBand(ReportComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);
        IReadOnlyList<ReportComponent> path = GetComponentHierarchy(component);
        return path.Count == 0
            ? (component.Left, component.Top)
            : (path.Sum(item => item.Left), path.Sum(item => item.Top));
    }

    /// <summary>选择目标组件的直接父容器；目标为顶级组件时保持当前选择。</summary>
    /// <param name="component">当前容器子对象。</param>
    public void SelectParentContainer(ReportComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);
        ContainerObject? owner = FindOwningContainer(component);
        if (owner is not null) SelectComponent(owner);
    }

    /// <summary>递归判断组件集合是否直接或间接包含目标组件。</summary>
    private static bool ContainsComponent(IEnumerable<ReportComponent> components, ReportComponent target) => components.Any(component =>
        ReferenceEquals(component, target) || component is ContainerObject container && ContainsComponent(container.Components, target));

    /// <summary>递归查找目标组件的直接容器父级。</summary>
    private static ContainerObject? FindOwningContainer(ContainerObject candidate, ReportComponent target)
    {
        if (candidate.Components.Contains(target)) return candidate;
        foreach (ContainerObject nested in candidate.Components.OfType<ContainerObject>())
        {
            ContainerObject? owner = FindOwningContainer(nested, target);
            if (owner is not null) return owner;
        }
        return null;
    }

    /// <summary>递归构建目标组件的容器祖先路径。</summary>
    private static bool TryBuildComponentHierarchy(IEnumerable<ReportComponent> components, ReportComponent target, List<ReportComponent> path)
    {
        foreach (ReportComponent component in components)
        {
            path.Add(component);
            if (ReferenceEquals(component, target)) return true;
            if (component is ContainerObject container && TryBuildComponentHierarchy(container.Components, target, path)) return true;
            path.RemoveAt(path.Count - 1);
        }
        return false;
    }

    /// <summary>获取组件的直接父集合；容器子对象返回父容器集合，顶级对象返回所属 Band 集合。</summary>
    private IList<ReportComponent>? GetOwnerComponents(ReportComponent component)
    {
        ContainerObject? container = FindOwningContainer(component);
        if (container is not null) return container.Components;
        return Report.Pages.SelectMany(page => page.Bands).FirstOrDefault(band => band.Components.Contains(component))?.Components;
    }

    /// <summary>深度优先枚举全部组件，供名称去重和撤销选择恢复复用。</summary>
    private static IEnumerable<ReportComponent> EnumerateComponents(IEnumerable<ReportComponent> components)
    {
        foreach (ReportComponent component in components)
        {
            yield return component;
            if (component is not ContainerObject container) continue;
            foreach (ReportComponent child in EnumerateComponents(container.Components)) yield return child;
        }
    }

    /// <summary>选择表格中的一个单元格，并同步所属表格、Band、页面和属性面板。</summary>
    /// <param name="table">拥有该单元格的表格。</param>
    /// <param name="cell">目标单元格。</param>
    /// <param name="extendRange">是否以首次选择为锚点扩展矩形范围，通常由 Shift 点击触发。</param>
    public void SelectTableCell(TableObject table, TableCell cell, bool extendRange = false)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(cell);
        if (!table.Rows.Any(row => row.Cells.Contains(cell))) return;
        TableCell? anchor = extendRange && ReferenceEquals(SelectedComponent, table) ? SelectedTableCell : null;
        if (extendRange && _selectedTableCellAnchor is not null) anchor = _selectedTableCellAnchor;
        UpdateComponentSelection(table, extendSelection: false);
        _selectedTableCell = cell;
        _selectedTableCellAnchor = anchor ?? cell;
        NotifyChanged();
    }

    /// <summary>清除表格内部单元格选择，但保持整表组件选中。</summary>
    public void ClearTableCellSelection()
    {
        if (_selectedTableCell is null) return;
        _selectedCellObject = null;
        _selectedTableCell = null;
        _selectedTableCellAnchor = null;
        NotifyChanged();
    }

    /// <summary>按行列方向移动当前表格单元格选择，并在不规则行中收敛到有效列。</summary>
    /// <param name="rowDelta">行方向增量，负数向上、正数向下。</param>
    /// <param name="columnDelta">列方向增量，负数向左、正数向右。</param>
    /// <returns>选择实际发生变化时返回 <see langword="true"/>。</returns>
    /// <param name="extendRange">是否保留锚点并扩展矩形范围。</param>
    public bool MoveTableCellSelection(int rowDelta, int columnDelta, bool extendRange = false)
    {
        if (SelectedComponent is not TableObject table || SelectedTableCell is null || table.Rows.Count == 0) return false;
        List<TableCellPlacement> placements = BuildTableCellPlacements(table);
        TableCellPlacement? current = placements.FirstOrDefault(item => ReferenceEquals(item.Cell, SelectedTableCell));
        if (current is null) return false;
        int currentRow = SelectedTableRowIndex;
        int currentColumn = SelectedTableColumnIndex;
        int rowCount = placements.Select(item => item.Row + item.RowSpan).DefaultIfEmpty(1).Max();
        int columnCount = placements.Select(item => item.Column + item.ColumnSpan).DefaultIfEmpty(1).Max();
        int targetRow = Math.Clamp(currentRow + (rowDelta > 0 ? current.RowSpan : rowDelta), 0, rowCount - 1);
        int targetColumn = Math.Clamp(currentColumn + (columnDelta > 0 ? current.ColumnSpan : columnDelta), 0, columnCount - 1);
        TableCell? target = placements.FirstOrDefault(item => Covers(item, targetRow, targetColumn))?.Cell;
        if (target is null) return false;
        if (ReferenceEquals(target, _selectedTableCell)) return false;
        if (!extendRange) _selectedTableCellAnchor = target;
        else _selectedTableCellAnchor ??= _selectedTableCell;
        _selectedCellObject = null;
        _selectedTableCell = target;
        NotifyChanged();
        return true;
    }

    /// <summary>按阅读顺序选择表格的前一个或后一个单元格，越过边界时循环。</summary>
    /// <param name="reverse">为 <see langword="true"/> 时向前移动，否则向后移动。</param>
    /// <returns>找到可选单元格时返回 <see langword="true"/>。</returns>
    public bool SelectNextTableCell(bool reverse = false)
    {
        if (SelectedComponent is not TableObject table || SelectedTableCell is not TableCell selected) return false;
        List<TableCell> cells = table.Rows.SelectMany(row => row.Cells).ToList();
        if (cells.Count == 0) return false;
        int currentIndex = cells.IndexOf(selected);
        int nextIndex = currentIndex < 0
            ? 0
            : (currentIndex + (reverse ? -1 : 1) + cells.Count) % cells.Count;
        _selectedCellObject = null;
        _selectedTableCell = cells[nextIndex];
        _selectedTableCellAnchor = _selectedTableCell;
        NotifyChanged();
        return true;
    }

    /// <summary>清空当前矩形选择中全部单元格的正文与表达式，并记录为一次可撤销编辑。</summary>
    /// <returns>确实清除了内容时返回 <see langword="true"/>。</returns>
    public bool ClearSelectedTableCellContent()
    {
        TableCell[] cells = SelectedTableCells.Where(cell => !string.IsNullOrEmpty(cell.Text) || !string.IsNullOrEmpty(cell.Expression)).ToArray();
        if (cells.Length == 0) return false;
        CaptureEditSnapshot();
        foreach (TableCell cell in cells)
        {
            cell.Text = string.Empty;
            cell.Expression = null;
        }
        MarkChanged();
        return true;
    }

    /// <summary>把当前矩形范围合并为左上角单元格，并保留左上角正文与格式。</summary>
    /// <returns>合并成功时返回 <see langword="true"/>。</returns>
    public bool MergeSelectedTableCells()
    {
        if (!TryResolveMergeSelection(out TableObject table, out List<TableCellPlacement> selected, out TableSelectionRange range)) return false;
        TableCellPlacement keeper = selected.OrderBy(item => item.Row).ThenBy(item => item.Column).First();
        CaptureEditSnapshot();
        foreach (TableCellPlacement placement in selected)
        {
            if (!ReferenceEquals(placement.Cell, keeper.Cell)) table.Rows[placement.OwnerRow].Cells.Remove(placement.Cell);
        }
        keeper.Cell.RowSpan = range.Bottom - range.Top + 1;
        keeper.Cell.ColumnSpan = range.Right - range.Left + 1;
        _selectedTableCell = keeper.Cell;
        _selectedTableCellAnchor = keeper.Cell;
        MarkChanged();
        return true;
    }

    /// <summary>把当前跨行或跨列单元格拆分为独立单元格，新增格继承原格格式但不复制正文。</summary>
    /// <returns>拆分成功时返回 <see langword="true"/>。</returns>
    public bool SplitSelectedTableCell()
    {
        if (SelectedComponent is not TableObject table || SelectedTableCell is not TableCell cell) return false;
        List<TableCellPlacement> placements = BuildTableCellPlacements(table);
        TableCellPlacement? source = placements.FirstOrDefault(item => ReferenceEquals(item.Cell, cell));
        if (source is null || (source.RowSpan <= 1 && source.ColumnSpan <= 1)) return false;

        CaptureEditSnapshot();
        Dictionary<TableCell, int> logicalColumns = placements.ToDictionary(item => item.Cell, item => item.Column);
        int lastRow = source.Row + source.RowSpan - 1;
        int lastColumn = source.Column + source.ColumnSpan - 1;
        TableCell? rangeEnd = null;
        source.Cell.RowSpan = 1;
        source.Cell.ColumnSpan = 1;
        for (int rowIndex = source.Row; rowIndex <= lastRow; rowIndex++)
        {
            TableRow row = table.Rows[rowIndex];
            List<(TableCell Cell, int Column)> additions = [];
            for (int columnIndex = source.Column; columnIndex <= lastColumn; columnIndex++)
            {
                if (rowIndex == source.Row && columnIndex == source.Column) continue;
                TableCoveredCell? saved = row.CoveredCells.FirstOrDefault(item => item.Column == columnIndex);
                TableCell created = saved?.Cell ?? CreateTableCellLike(source.Cell);
                // 拆分得到独立格；原先覆盖格的正文与格式恢复，但不能复活隐藏跨度。
                created.RowSpan = 1; created.ColumnSpan = 1;
                if (saved is not null) row.CoveredCells.Remove(saved);
                additions.Add((created, columnIndex));
                logicalColumns[created] = columnIndex;
                rangeEnd = created;
            }
            row.Cells.AddRange(additions.Select(item => item.Cell));
            row.Cells.Sort((left, right) => logicalColumns[left].CompareTo(logicalColumns[right]));
        }
        _selectedTableCellAnchor = source.Cell;
        _selectedTableCell = rangeEnd ?? source.Cell;
        MarkChanged();
        return true;
    }

    /// <summary>解析并校验当前选择能否无空洞地覆盖一个矩形。</summary>
    private bool TryResolveMergeSelection(out TableObject table, out List<TableCellPlacement> selected, out TableSelectionRange range)
    {
        table = null!;
        selected = [];
        range = default;
        if (SelectedComponent is not TableObject selectedTable || SelectedTableCell is not TableCell current) return false;
        table = selectedTable;
        List<TableCellPlacement> placements = BuildTableCellPlacements(table);
        TableCell anchor = placements.Any(item => ReferenceEquals(item.Cell, _selectedTableCellAnchor)) ? _selectedTableCellAnchor! : current;
        range = ResolveTableSelectionRange(placements, anchor, current);
        TableSelectionRange resolvedRange = range;
        selected = placements.Where(item => Intersects(item, resolvedRange)).ToList();
        if (selected.Count <= 1 || selected.Any(item => item.Row < resolvedRange.Top || item.Column < resolvedRange.Left || item.Row + item.RowSpan - 1 > resolvedRange.Bottom || item.Column + item.ColumnSpan - 1 > resolvedRange.Right)) return false;
        for (int row = resolvedRange.Top; row <= resolvedRange.Bottom; row++)
        {
            for (int column = resolvedRange.Left; column <= resolvedRange.Right; column++)
            {
                if (selected.Count(item => Covers(item, row, column)) != 1) return false;
            }
        }
        return true;
    }

    /// <summary>构建包含跨行占位的逻辑表格网格，避免用原始列表下标误判列位置。</summary>
    private static List<TableCellPlacement> BuildTableCellPlacements(TableObject table)
    {
        List<TableCellPlacement> result = [];
        HashSet<(int Row, int Column)> occupied = [];
        for (int rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            int columnIndex = 0;
            foreach (TableCell cell in table.Rows[rowIndex].Cells)
            {
                while (occupied.Contains((rowIndex, columnIndex))) columnIndex++;
                int rowSpan = Math.Max(1, cell.RowSpan);
                int columnSpan = Math.Max(1, cell.ColumnSpan);
                result.Add(new TableCellPlacement(cell, rowIndex, rowIndex, columnIndex, rowSpan, columnSpan));
                for (int row = rowIndex; row < rowIndex + rowSpan; row++)
                {
                    for (int column = columnIndex; column < columnIndex + columnSpan; column++) occupied.Add((row, column));
                }
                columnIndex += columnSpan;
            }
        }
        return result;
    }

    /// <summary>扩展选区直到完整包含与边界相交的既有合并单元格。</summary>
    private static TableSelectionRange ResolveTableSelectionRange(List<TableCellPlacement> placements, TableCell anchor, TableCell current)
    {
        TableCellPlacement first = placements.First(item => ReferenceEquals(item.Cell, anchor));
        TableCellPlacement last = placements.First(item => ReferenceEquals(item.Cell, current));
        TableSelectionRange range = new(
            Math.Min(first.Row, last.Row),
            Math.Min(first.Column, last.Column),
            Math.Max(first.Row + first.RowSpan - 1, last.Row + last.RowSpan - 1),
            Math.Max(first.Column + first.ColumnSpan - 1, last.Column + last.ColumnSpan - 1));
        bool changed;
        do
        {
            changed = false;
            foreach (TableCellPlacement item in placements.Where(item => Intersects(item, range)))
            {
                TableSelectionRange expanded = new(Math.Min(range.Top, item.Row), Math.Min(range.Left, item.Column), Math.Max(range.Bottom, item.Row + item.RowSpan - 1), Math.Max(range.Right, item.Column + item.ColumnSpan - 1));
                if (expanded != range) { range = expanded; changed = true; }
            }
        }
        while (changed);
        return range;
    }

    private static bool Covers(TableCellPlacement item, int row, int column) => row >= item.Row && row < item.Row + item.RowSpan && column >= item.Column && column < item.Column + item.ColumnSpan;

    private static bool Intersects(TableCellPlacement item, TableSelectionRange range) => item.Row <= range.Bottom && item.Row + item.RowSpan - 1 >= range.Top && item.Column <= range.Right && item.Column + item.ColumnSpan - 1 >= range.Left;

    private sealed record TableCellPlacement(TableCell Cell, int OwnerRow, int Row, int Column, int RowSpan, int ColumnSpan);

    private readonly record struct TableSelectionRange(int Top, int Left, int Bottom, int Right);

    /// <summary>保存矩形单元格剪贴板的尺寸和逐格 JSON 快照。</summary>
    private sealed record TableCellClipboard(int RowCount, int ColumnCount, string[][] Cells);

    /// <summary>根据当前格和锚点解析稳定的表格矩形选择。</summary>
    private bool TryGetCurrentTableSelection(out TableObject table, out List<TableCellPlacement> placements, out TableSelectionRange range)
    {
        table = null!;
        placements = [];
        range = default;
        if (SelectedComponent is not TableObject selectedTable || SelectedTableCell is not TableCell current) return false;
        table = selectedTable;
        placements = BuildTableCellPlacements(table);
        TableCell anchor = placements.Any(item => ReferenceEquals(item.Cell, _selectedTableCellAnchor)) ? _selectedTableCellAnchor! : current;
        range = ResolveTableSelectionRange(placements, anchor, current);
        return true;
    }

    /// <summary>判断组件是否支持在设计画布中双击原位编辑主要显示文本。</summary>
    /// <param name="component">待判断的报表组件。</param>
    /// <returns>支持原位编辑时返回 <see langword="true"/>。</returns>
    public static bool CanInlineEdit(ReportComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);
        return component is TextObject or RichTextObject or CheckBoxObject or ChartObject or MatrixObject;
    }

    /// <summary>获取表格单元格在画布编辑器中应显示的文本；表达式优先于静态文本。</summary>
    /// <param name="cell">目标表格单元格。</param>
    /// <returns>当前可见的表达式或静态文本。</returns>
    public static string GetTableCellInlineEditText(TableCell cell)
    {
        ArgumentNullException.ThrowIfNull(cell);
        return string.IsNullOrWhiteSpace(cell.Expression) ? cell.Text : cell.Expression;
    }

    /// <summary>更新表格单元格的画布内文本，并把一次提交记录为一个撤销步骤。</summary>
    /// <param name="table">拥有该单元格的表格组件。</param>
    /// <param name="cell">目标表格单元格。</param>
    /// <param name="value">用户提交的内容。</param>
    public void UpdateTableCellInlineText(TableObject table, TableCell cell, string? value)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(cell);
        if (!table.Rows.Any(row => row.Cells.Contains(cell))) return;
        string normalized = value ?? string.Empty;
        if (string.Equals(GetTableCellInlineEditText(cell), normalized, StringComparison.Ordinal)) return;

        CaptureEditSnapshot();
        // 已绑定表达式的单元格继续编辑表达式；普通标题单元格仍编辑静态文本，避免悄悄改变字段语义。
        if (string.IsNullOrWhiteSpace(cell.Expression)) cell.Text = normalized;
        else cell.Expression = string.IsNullOrWhiteSpace(normalized) ? null : normalized;
        SelectedComponent = table;
        if (!_selectedComponents.Contains(table)) ResetComponentSelection(table);
        MarkChanged();
    }

    /// <summary>获取 Matrix 指定设计区域在画布编辑器中显示的内容。</summary>
    /// <param name="matrix">目标交叉表。</param>
    /// <param name="target">待编辑区域。</param>
    /// <returns>区域对应的标题或表达式。</returns>
    public static string GetMatrixInlineEditText(MatrixObject matrix, MatrixInlineEditTarget target)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        return target switch
        {
            MatrixInlineEditTarget.Corner => matrix.CornerText,
            MatrixInlineEditTarget.RowDimension => matrix.RowDimensions.FirstOrDefault()?.Expression ?? matrix.RowExpression ?? string.Empty,
            MatrixInlineEditTarget.ColumnDimension => matrix.ColumnDimensions.FirstOrDefault()?.Expression ?? matrix.ColumnExpression ?? string.Empty,
            MatrixInlineEditTarget.Value => matrix.ValueExpression ?? string.Empty,
            MatrixInlineEditTarget.Total => matrix.TotalText,
            _ => string.Empty,
        };
    }

    /// <summary>更新 Matrix 画布区域对应的标题或表达式，并创建一个撤销步骤。</summary>
    /// <param name="matrix">目标交叉表。</param>
    /// <param name="target">待编辑区域。</param>
    /// <param name="value">用户提交的内容。</param>
    public void UpdateMatrixInlineText(MatrixObject matrix, MatrixInlineEditTarget target, string? value)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        string normalized = value ?? string.Empty;
        if (string.Equals(GetMatrixInlineEditText(matrix, target), normalized, StringComparison.Ordinal)) return;

        CaptureEditSnapshot();
        switch (target)
        {
            case MatrixInlineEditTarget.Corner: matrix.CornerText = normalized; break;
            case MatrixInlineEditTarget.RowDimension when matrix.RowDimensions.Count > 0: matrix.RowDimensions[0].Expression = normalized; break;
            case MatrixInlineEditTarget.RowDimension: matrix.RowExpression = string.IsNullOrWhiteSpace(normalized) ? null : normalized; break;
            case MatrixInlineEditTarget.ColumnDimension when matrix.ColumnDimensions.Count > 0: matrix.ColumnDimensions[0].Expression = normalized; break;
            case MatrixInlineEditTarget.ColumnDimension: matrix.ColumnExpression = string.IsNullOrWhiteSpace(normalized) ? null : normalized; break;
            case MatrixInlineEditTarget.Value: matrix.ValueExpression = string.IsNullOrWhiteSpace(normalized) ? null : normalized; break;
            case MatrixInlineEditTarget.Total: matrix.TotalText = normalized; break;
        }
        SelectedComponent = matrix;
        if (!_selectedComponents.Contains(matrix)) ResetComponentSelection(matrix);
        MarkChanged();
    }

    /// <summary>获取组件在画布原位编辑器中显示的文本。</summary>
    /// <param name="component">目标组件。</param>
    /// <returns>组件的主要显示文本。</returns>
    public static string GetInlineEditText(ReportComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);
        return component switch
        {
            TextObject text => string.IsNullOrWhiteSpace(text.Expression) ? text.Text : text.Expression,
            RichTextObject richText => richText.Content,
            CheckBoxObject checkBox => checkBox.Text,
            ChartObject chart => chart.Title,
            MatrixObject matrix => matrix.CornerText,
            _ => string.Empty,
        };
    }

    /// <summary>更新组件的主要显示文本，并创建一次可撤销编辑。</summary>
    /// <param name="component">目标组件。</param>
    /// <param name="value">提交的新文本。</param>
    public void UpdateComponentInlineText(ReportComponent component, string? value)
    {
        ArgumentNullException.ThrowIfNull(component);
        if (!CanInlineEdit(component)) return;
        string normalized = value ?? string.Empty;
        if (string.Equals(GetInlineEditText(component), normalized, StringComparison.Ordinal)) return;

        CaptureEditSnapshot();
        switch (component)
        {
            case TextObject text when !string.IsNullOrWhiteSpace(text.Expression): text.Expression = normalized; break;
            case TextObject text: text.Text = normalized; break;
            case RichTextObject richText: richText.Content = normalized; break;
            case CheckBoxObject checkBox: checkBox.Text = normalized; break;
            case ChartObject chart: chart.Title = normalized; break;
            case MatrixObject matrix: matrix.CornerText = normalized; break;
        }
        SelectedComponent = component;
        if (!_selectedComponents.Contains(component)) ResetComponentSelection(component);
        MarkChanged();
    }
    /// <summary>获取当前选择中是否存在可剪切的未锁定组件。</summary>
    public bool CanCutSelectedComponents => SelectedBand is not null && _selectedComponents.Any(component => !component.IsLocked && GetOwnerComponents(component) is not null);

    /// <summary>获取内部组件剪贴板是否包含可粘贴内容。</summary>
    public bool CanPasteComponents => SelectedBand is not null && _componentClipboard.Count > 0;

    /// <summary>复制当前单元格矩形或组件选择，优先处理表格内部选择。</summary>
    public void CopySelection()
    {
        if (SelectedCellObject is not null) return;
        if (SelectedTableCell is not null)
        {
            CopySelectedTableCells();
            return;
        }
        CopySelectedComponents();
    }

    /// <summary>剪切当前单元格矩形内容或未锁定组件，优先处理表格内部选择。</summary>
    public void CutSelection()
    {
        if (SelectedCellObject is not null) return;
        if (SelectedTableCell is not null)
        {
            if (!TryCreateTableCellClipboard(out TableCellClipboard clipboard)) return;
            _tableCellClipboard = clipboard;
            _componentClipboard.Clear();
            TableCell[] cells = SelectedTableCells.ToArray();
            CaptureEditSnapshot();
            foreach (TableCell cell in cells)
            {
                cell.Text = string.Empty;
                cell.Expression = null;
            }
            StatusMessage = $"已剪切 {cells.Length} 个单元格的内容和格式。";
            MarkChanged();
            return;
        }
        CutSelectedComponents();
    }

    /// <summary>把当前内部剪贴板粘贴到表格当前格或所选 Band。</summary>
    public void PasteSelection()
    {
        if (SelectedCellObject is not null) return;
        if (SelectedTableCell is not null && _tableCellClipboard is not null)
        {
            PasteTableCells(_tableCellClipboard);
            return;
        }
        PasteCopiedComponents();
    }

    /// <summary>复制规则矩形单元格的内容与格式，不改变报表内容。</summary>
    private void CopySelectedTableCells()
    {
        if (!TryCreateTableCellClipboard(out TableCellClipboard clipboard)) return;
        _tableCellClipboard = clipboard;
        _componentClipboard.Clear();
        StatusMessage = $"已复制 {clipboard.RowCount * clipboard.ColumnCount} 个单元格。";
        NotifyChanged();
    }

    /// <summary>把当前逻辑矩形序列化为稳定快照；合并格需先拆分，避免粘贴时隐式破坏结构。</summary>
    private bool TryCreateTableCellClipboard(out TableCellClipboard clipboard)
    {
        clipboard = null!;
        if (!TryGetCurrentTableSelection(out _, out List<TableCellPlacement> placements, out TableSelectionRange range)) return false;
        int rowCount = range.Bottom - range.Top + 1;
        int columnCount = range.Right - range.Left + 1;
        string[][] cells = new string[rowCount][];
        for (int rowOffset = 0; rowOffset < rowCount; rowOffset++)
        {
            cells[rowOffset] = new string[columnCount];
            for (int columnOffset = 0; columnOffset < columnCount; columnOffset++)
            {
                TableCellPlacement? placement = placements.FirstOrDefault(item => item.Row == range.Top + rowOffset && item.Column == range.Left + columnOffset);
                if (placement is null || placement.RowSpan != 1 || placement.ColumnSpan != 1)
                {
                    StatusMessage = "包含合并单元格的选区请先拆分，再复制或剪切。";
                    NotifyChanged();
                    return false;
                }
                cells[rowOffset][columnOffset] = JsonSerializer.Serialize(placement.Cell);
            }
        }
        clipboard = new TableCellClipboard(rowCount, columnCount, cells);
        return true;
    }

    /// <summary>从当前格开始粘贴矩形内容与格式，目标越界或包含合并格时保持模板不变。</summary>
    private void PasteTableCells(TableCellClipboard clipboard)
    {
        if (SelectedComponent is not TableObject table || SelectedTableCell is not TableCell current) return;
        List<TableCellPlacement> placements = BuildTableCellPlacements(table);
        TableCellPlacement? start = placements.FirstOrDefault(item => ReferenceEquals(item.Cell, current));
        if (start is null) return;
        List<TableCell> targets = [];
        for (int rowOffset = 0; rowOffset < clipboard.RowCount; rowOffset++)
        {
            for (int columnOffset = 0; columnOffset < clipboard.ColumnCount; columnOffset++)
            {
                TableCellPlacement? target = placements.FirstOrDefault(item => item.Row == start.Row + rowOffset && item.Column == start.Column + columnOffset);
                if (target is null || target.RowSpan != 1 || target.ColumnSpan != 1)
                {
                    StatusMessage = "粘贴范围超出表格边界或包含合并单元格，模板未修改。";
                    NotifyChanged();
                    return;
                }
                targets.Add(target.Cell);
            }
        }

        CaptureEditSnapshot();
        int targetIndex = 0;
        for (int rowOffset = 0; rowOffset < clipboard.RowCount; rowOffset++)
        {
            for (int columnOffset = 0; columnOffset < clipboard.ColumnCount; columnOffset++)
            {
                TableCell source = JsonSerializer.Deserialize<TableCell>(clipboard.Cells[rowOffset][columnOffset])
                    ?? throw new InvalidOperationException("单元格剪贴板内容无效。");
                CopyTableCellContentAndStyle(source, targets[targetIndex++]);
            }
        }
        _selectedTableCellAnchor = targets[0];
        _selectedTableCell = targets[^1];
        StatusMessage = $"已粘贴 {targets.Count} 个单元格。";
        MarkChanged();
    }

    /// <summary>复制单元格正文和格式，但保留目标格现有跨度以维护表结构。</summary>
    internal static void CopyTableCellContentAndStyle(TableCell source, TableCell target)
    {
        target.Text = source.Text;
        target.Expression = source.Expression;
        target.AllowExpressions = source.AllowExpressions;
        target.WordWrap = source.WordWrap;
        target.CanBreak = source.CanBreak;
        target.Padding = source.Padding?.Clone();
        target.FontFamily = source.FontFamily;
        target.Foreground = source.Foreground;
        target.Background = source.Background;
        target.FontSize = source.FontSize;
        target.Bold = source.Bold;
        target.Italic = source.Italic;
        target.FormatString = source.FormatString;
        target.NumberFormat = CloneNumberFormat(source.NumberFormat);
        target.ValueFormat = CloneValueFormat(source.ValueFormat);
        target.AdditionalFormats = source.AdditionalFormats.Select(CloneExpressionFormat).ToList();
        target.ConditionalFormats = source.ConditionalFormats.Select(CloneConditionalFormat).ToList();
        target.HorizontalAlignment = source.HorizontalAlignment;
        target.VerticalAlignment = source.VerticalAlignment;
        target.BorderLines = source.BorderLines;
        target.BorderColor = source.BorderColor;
        target.BorderWidth = source.BorderWidth;
        target.BorderSides = source.BorderSides?.Clone();
        target.BorderStyle = source.BorderStyle;
    }

    /// <summary>复制数值显示配置供外观及格式子编辑器独立提交，不共享父模型的可变配置。</summary>
    internal static ReportNumberFormat? CloneNumberFormat(ReportNumberFormat? source)
        => source is null ? null : new ReportNumberFormat
        {
            Currency = source.Currency, Percent = source.Percent, PercentSymbol = source.PercentSymbol, UseLocale = source.UseLocale, DecimalDigits = source.DecimalDigits,
            DecimalSeparator = source.DecimalSeparator, GroupSeparator = source.GroupSeparator,
            CurrencySymbol = source.CurrencySymbol, PositivePattern = source.PositivePattern, NegativePattern = source.NegativePattern,
        };

    /// <summary>复制值显示配置，不共享编辑器及单元格间的可变对象。</summary>
    internal static ReportValueFormat? CloneValueFormat(ReportValueFormat? source)
        => source is null ? null : new ReportValueFormat { Kind = source.Kind, Format = source.Format, TrueText = source.TrueText, FalseText = source.FalseText };

    /// <summary>复制后续表达式的完整位置配置，表格/Matrix副本不共享可变数字或值策略。</summary>
    internal static ReportExpressionFormat CloneExpressionFormat(ReportExpressionFormat source)
        => new() { NumberFormat = CloneNumberFormat(source.NumberFormat), ValueFormat = CloneValueFormat(source.ValueFormat) };

    /// <summary>将当前选中组件深拷贝到设计器内部剪贴板，不修改报表内容。</summary>
    public void CopySelectedComponents()
    {
        _tableCellClipboard = null;
        _componentClipboard.Clear();
        foreach (ReportComponent component in _selectedComponents)
        {
            _componentClipboard.Add(JsonSerializer.Serialize<ReportComponent>(component));
        }
        _pasteSequence = 0;
        StatusMessage = _componentClipboard.Count == 0 ? "没有可复制的组件。" : $"已复制 {_componentClipboard.Count} 个组件。";
        NotifyChanged();
    }

    /// <summary>
    /// 将当前选择中的未锁定组件剪切到内部剪贴板。锁定组件保留在画布，整批删除只形成一个撤销步骤。
    /// </summary>
    public void CutSelectedComponents()
    {
        if (SelectedBand is null) return;
        ReportComponent[] cutComponents = _selectedComponents.Where(component => !component.IsLocked).ToArray();
        if (cutComponents.Length == 0)
        {
            StatusMessage = "锁定组件不能剪切。";
            NotifyChanged();
            return;
        }

        _componentClipboard.Clear();
        _tableCellClipboard = null;
        _componentClipboard.AddRange(cutComponents.Select(component => JsonSerializer.Serialize<ReportComponent>(component)));
        _pasteSequence = 0;
        CaptureEditSnapshot();
        foreach (ReportComponent component in cutComponents)
        {
            GetOwnerComponents(component)?.Remove(component);
            _selectedComponents.Remove(component);
        }

        SelectedComponent = _selectedComponents.LastOrDefault();
        StatusMessage = $"已剪切 {cutComponents.Length} 个组件。";
        MarkChanged();
    }
    /// <summary>将内部剪贴板组件粘贴到当前报表带，并生成新标识、唯一名称和级联偏移。</summary>
    public void PasteCopiedComponents()
    {
        if (SelectedBand is null || _componentClipboard.Count == 0) return;
        IList<ReportComponent> targetComponents = SelectedComponent is not null
            ? GetOwnerComponents(SelectedComponent) ?? SelectedBand.Components
            : SelectedBand.Components;
        CaptureEditSnapshot();
        _pasteSequence++;
        _selectedComponents.Clear();
        foreach (string json in _componentClipboard)
        {
            ReportComponent component = JsonSerializer.Deserialize<ReportComponent>(json)
                ?? throw new InvalidOperationException("组件剪贴板内容无效，无法粘贴。");
            component.Id = Guid.NewGuid().ToString("N");
            string copiedName = CreateUniqueComponentName(component.Name);
            RenameMatrixConditionReferences(component, component.Name, copiedName);
            component.Name = copiedName;
            targetComponents.Add(component);
            ApplyComponentBounds(component, component.Left + (5 * _pasteSequence), component.Top + (5 * _pasteSequence), component.Width, component.Height);
            _selectedComponents.Add(component);
        }
        SelectedComponent = _selectedComponents.LastOrDefault();
        MarkChanged();
    }

    /// <summary>深拷贝当前选中组件并立即粘贴一份。</summary>
    public void DuplicateSelectedComponents()
    {
        CopySelectedComponents();
        PasteCopiedComponents();
    }

    private string CreateUniqueComponentName(string sourceName)
    {
        string rootName = string.IsNullOrWhiteSpace(sourceName) ? "Component" : sourceName;
        string candidate = $"{rootName}Copy";
        int suffix = 2;
        HashSet<string> existingNames = EnumerateComponents(Report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components))
            .Select(component => component.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        while (existingNames.Contains(candidate)) candidate = $"{rootName}Copy{suffix++}";
        return candidate;
    }

    /// <summary>清空画布组件选择，用于 Esc 取消选择。</summary>
    public void ClearComponentSelection()
    {
        ResetComponentSelection();
        SelectedComponent = null;
        NotifyChanged();
    }

    /// <summary>
    /// 选择当前报表带中的全部组件。
    /// </summary>
    public void SelectAllComponentsInSelectedBand()
    {
        if (SelectedBand is null)
        {
            return;
        }

        _selectedComponents.Clear();
        _selectedComponents.AddRange(SelectedBand.Components);
        SelectedComponent = _selectedComponents.LastOrDefault();
        NotifyChanged();
    }

    /// <summary>
    /// 在画布拖动过程中将全部选中组件作为一个整体移动，不额外创建撤销快照。
    /// </summary>
    /// <param name="anchor">鼠标直接拖动的锚点组件。</param>
    /// <param name="left">锚点目标左坐标。</param>
    /// <param name="top">锚点目标上坐标。</param>
    public void PreviewMoveSelectedComponents(ReportComponent anchor, double left, double top)
    {
        if (MoveSelectedComponentsCore(anchor, left, top, IsGridSnapEnabled)) MarkChanged(geometryOnly: true);
    }

    /// <summary>
    /// 将当前选中组件从一个报表带迁移到另一个报表带，并保持组件间的相对位置。
    /// 画布在拖动开始时已经创建撤销快照，因此本方法只负责最终提交，不重复入栈。
    /// </summary>
    /// <param name="sourceBand">组件当前所属的报表带。</param>
    /// <param name="targetBand">接收组件的目标报表带。</param>
    /// <param name="anchor">用户直接拖动的锚点组件。</param>
    /// <param name="left">锚点在目标报表带内的左坐标。</param>
    /// <param name="top">锚点在目标报表带内的上坐标。</param>
    public void MoveSelectedComponentsToBand(ReportBand sourceBand, ReportBand targetBand, ReportComponent anchor, double left, double top)
    {
        ArgumentNullException.ThrowIfNull(sourceBand);
        ArgumentNullException.ThrowIfNull(targetBand);
        ArgumentNullException.ThrowIfNull(anchor);
        if (sourceBand == targetBand || !sourceBand.Components.Contains(anchor)) return;

        List<ReportComponent> moving = _selectedComponents.Where(component => sourceBand.Components.Contains(component) && !component.IsLocked).ToList();
        if (anchor.IsLocked) return;
        if (!moving.Contains(anchor)) moving = [anchor];
        foreach (ReportComponent component in moving)
        {
            sourceBand.Components.Remove(component);
            targetBand.Components.Add(component);
        }

        _selectedComponents.Clear();
        _selectedComponents.AddRange(moving);
        SelectedBand = targetBand;
        SelectedPage = Report.Pages.FirstOrDefault(page => page.Bands.Contains(targetBand)) ?? SelectedPage;
        MoveSelectedComponentsCore(anchor, left, top, IsGridSnapEnabled);
        SelectedComponent = anchor;
        StatusMessage = $"已将 {moving.Count} 个组件移动到 {targetBand.Name}。";
        MarkChanged();
    }
    /// <summary>
    /// 使用键盘将选中组件整体移动指定距离，并创建一次撤销快照。
    /// </summary>
    /// <param name="deltaLeft">水平位移，单位为毫米。</param>
    /// <param name="deltaTop">垂直位移，单位为毫米。</param>
    public void NudgeSelectedComponents(double deltaLeft, double deltaTop)
    {
        if (SelectedComponent is null || SelectedComponent.IsLocked || _selectedComponents.Count == 0)
        {
            return;
        }

        CaptureEditSnapshot();
        if (MoveSelectedComponentsCore(SelectedComponent, SelectedComponent.Left + deltaLeft, SelectedComponent.Top + deltaTop, false)) MarkChanged(geometryOnly: true);
    }

    /// <summary>
    /// 使用键盘同时调整全部未锁定选中组件的宽高，并为整批操作创建一次撤销快照。
    /// </summary>
    /// <param name="deltaWidth">宽度变化量，单位为毫米；负数表示缩小。</param>
    /// <param name="deltaHeight">高度变化量，单位为毫米；负数表示缩小。</param>
    public void ResizeSelectedComponents(double deltaWidth, double deltaHeight)
    {
        List<ReportComponent> components = _selectedComponents.Where(component => !component.IsLocked).ToList();
        if (components.Count == 0 || (Math.Abs(deltaWidth) < .001 && Math.Abs(deltaHeight) < .001)) return;

        CaptureEditSnapshot();
        foreach (ReportComponent component in components)
        {
            ApplyComponentBounds(component, component.Left, component.Top, component.Width + deltaWidth, component.Height + deltaHeight);
        }
        MarkChanged(geometryOnly: true);
    }

    /// <summary>
    /// 按 Band 中的层级顺序选择前一个或后一个组件，越过首尾时循环。
    /// </summary>
    /// <param name="reverse">为真时选择前一个，否则选择后一个。</param>
    public void SelectNextComponent(bool reverse = false)
    {
        IList<ReportComponent>? siblings = SelectedComponent is null ? SelectedBand?.Components : GetOwnerComponents(SelectedComponent);
        if (siblings?.Count is not > 0) return;
        int currentIndex = SelectedComponent is null ? -1 : siblings.IndexOf(SelectedComponent);
        int offset = reverse ? -1 : 1;
        int nextIndex = currentIndex < 0
            ? (reverse ? siblings.Count - 1 : 0)
            : (currentIndex + offset + siblings.Count) % siblings.Count;
        SelectComponent(siblings[nextIndex]);
    }

    /// <summary>
    /// 在当前 Band 中选择指定方向上距离主对象最近的组件；该方向没有对象时保持原选择。
    /// </summary>
    /// <param name="direction">空间导航方向。</param>
    public void SelectComponentInDirection(ComponentNavigationDirection direction)
    {
        IList<ReportComponent>? siblings = SelectedComponent is null ? SelectedBand?.Components : GetOwnerComponents(SelectedComponent);
        if (siblings?.Count is not > 0)
        {
            return;
        }
        if (SelectedComponent is null)
        {
            SelectComponent(siblings[0]);
            return;
        }

        double sourceX = SelectedComponent.Left + (SelectedComponent.Width / 2);
        double sourceY = SelectedComponent.Top + (SelectedComponent.Height / 2);
        bool horizontal = direction is ComponentNavigationDirection.Left or ComponentNavigationDirection.Right;
        ReportComponent? nearest = null;
        double bestScore = double.PositiveInfinity;
        // 按原有图层顺序遍历。同分时保留先出现的对象，无需为每个候选再查一次索引。
        foreach (ReportComponent candidate in siblings)
        {
            if (candidate == SelectedComponent) continue;
            double dx = candidate.Left + candidate.Width / 2 - sourceX;
            double dy = candidate.Top + candidate.Height / 2 - sourceY;
            double primary = direction switch
            {
                ComponentNavigationDirection.Left => -dx,
                ComponentNavigationDirection.Right => dx,
                ComponentNavigationDirection.Up => -dy,
                ComponentNavigationDirection.Down => dy,
                _ => 0,
            };
            double secondary = Math.Abs(horizontal ? dy : dx);
            if (!(primary > .001 && primary >= secondary * .5)) continue;

            double score = primary + secondary * .35;
            if (nearest is not null && score >= bestScore) continue;
            nearest = candidate;
            bestScore = score;
        }

        if (nearest is not null) SelectComponent(nearest);
    }
    private bool MoveSelectedComponentsCore(ReportComponent anchor, double left, double top, bool snapToGrid)
    {
        if (anchor.IsLocked) return false;
        // 顶层拖动只检查当前带，子对象才需要搜索容器树。直接父级同时用于边界约束。
        bool topLevel = SelectedBand?.Components.Contains(anchor) == true;
        ContainerObject? ownerContainer = topLevel ? null : FindOwningContainer(anchor);
        IReadOnlyList<ReportComponent> ownerComponents = ownerContainer?.Components ?? SelectedBand?.Components ?? [anchor];
        IReadOnlyList<ReportComponent> components;
        if (_selectedComponents.Count < 2 || !_selectedComponents.Contains(anchor))
        {
            if (!topLevel && !ownerComponents.Contains(anchor)) return false;
            components = [anchor];
        }
        else
        {
            HashSet<ReportComponent> siblings = ownerComponents.ToHashSet();
            components = _selectedComponents.Where(component => !component.IsLocked && siblings.Contains(component)).ToList();
            if (components.Count == 0) return false;
        }
        if (snapToGrid)
        {
            left = SnapToGrid(left);
            top = SnapToGrid(top);
        }

        return ApplyComponentMoveGroup(components, anchor, ownerContainer, left, top);
    }

    /// <summary>纯移动只改位置，不委托缩放归一化；否则零位移也会裁短超宽导入表，并改变表行高。</summary>
    private bool ApplyComponentMoveGroup(IReadOnlyList<ReportComponent> components, ReportComponent anchor,
        ContainerObject? ownerContainer, double left, double top)
    {
        double deltaLeft = left - anchor.Left;
        double deltaTop = top - anchor.Top;
        double pageWidth = ownerContainer?.Width ?? SelectedPage?.Settings.Width ?? 210;
        double bandHeight = ownerContainer?.Height ?? SelectedBand?.Height ?? components.Max(component => component.Top + component.Height);

        // 先按整组外接矩形限制位移，再统一应用相同增量，避免靠近边界时组件间距发生变化。
        double groupLeft = components.Min(component => DesignerLineGeometry.Bounds(component).Left);
        bool wideTable = components.Any(component => SupportsHorizontalDesignOverflow(component, ownerContainer));
        double maximumLeftDelta = wideTable ? pageWidth - 5 - groupLeft : pageWidth - components.Max(component => DesignerLineGeometry.Bounds(component).Right);
        deltaLeft = ClampGroupDelta(deltaLeft, -groupLeft, maximumLeftDelta);
        deltaTop = ClampGroupDelta(deltaTop, -components.Min(component => DesignerLineGeometry.Bounds(component).Top),
            bandHeight - components.Max(component => DesignerLineGeometry.Bounds(component).Bottom));
        if (Math.Abs(deltaLeft) < .000001 && Math.Abs(deltaTop) < .000001) return false;
        foreach (ReportComponent component in components)
        {
            component.Left += deltaLeft; component.Top += deltaTop;
        }
        return true;
    }
    private static double ClampGroupDelta(double delta, double minimum, double maximum)
    {
        // 整组尺寸已大于可用区域时不存在合法区间，保持该方向原位比改变组件间距更安全。
        return minimum <= maximum ? Math.Clamp(delta, minimum, maximum) : 0;
    }
    /// <summary>
    /// 将多选组件按照主选组件的边界进行对齐。少于两个组件时不修改报表。
    /// </summary>
    /// <param name="alignment">对齐方式。</param>
    public void AlignSelectedComponents(ComponentAlignment alignment)
    {
        if (SelectedComponent is null || _selectedComponents.Count < 2)
        {
            return;
        }

        CaptureEditSnapshot();
        var anchor = DesignerLineGeometry.Bounds(SelectedComponent);
        foreach (ReportComponent component in _selectedComponents.Where(item => item != SelectedComponent && !item.IsLocked))
        {
            var box = DesignerLineGeometry.Bounds(component);
            (double left, double top) = alignment switch
            {
                ComponentAlignment.Left => (anchor.Left, box.Top),
                ComponentAlignment.HorizontalCenter => (anchor.Left + ((anchor.Width - box.Width) / 2), box.Top),
                ComponentAlignment.Right => (anchor.Right - box.Width, box.Top),
                ComponentAlignment.Top => (box.Left, anchor.Top),
                ComponentAlignment.VerticalCenter => (box.Left, anchor.Top + ((anchor.Height - box.Height) / 2)),
                ComponentAlignment.Bottom => (box.Left, anchor.Bottom - box.Height),
                _ => throw new ArgumentOutOfRangeException(nameof(alignment), alignment, "未知的组件对齐方式。"),
            };
            ApplyComponentBounds(component, left - Math.Min(component.Width, 0), top - Math.Min(component.Height, 0), component.Width, component.Height);
        }

        MarkChanged();
    }

    /// <summary>
    /// 在首尾组件位置不变的前提下，将至少三个选中组件按相同间距分布。
    /// </summary>
    /// <param name="direction">分布方向。</param>
    public void DistributeSelectedComponents(ComponentDistribution direction)
    {
        if (_selectedComponents.Count < 3)
        {
            return;
        }

        CaptureEditSnapshot();
        List<ReportComponent> components = direction == ComponentDistribution.Horizontal
            ? _selectedComponents.OrderBy(component => DesignerLineGeometry.Bounds(component).Left).ToList()
            : _selectedComponents.OrderBy(component => DesignerLineGeometry.Bounds(component).Top).ToList();

        // 间距以组件外边缘计算，首尾不动可以避免一次分布导致整组对象意外漂移。
        double occupiedLength = direction == ComponentDistribution.Horizontal
            ? components.Sum(component => Math.Abs(component.Width))
            : components.Sum(component => Math.Abs(component.Height));
        var first = DesignerLineGeometry.Bounds(components[0]);
        var last = DesignerLineGeometry.Bounds(components[^1]);
        double rangeStart = direction == ComponentDistribution.Horizontal ? first.Left : first.Top;
        double rangeEnd = direction == ComponentDistribution.Horizontal ? last.Right : last.Bottom;
        double gap = (rangeEnd - rangeStart - occupiedLength) / (components.Count - 1);
        double cursor = rangeStart;

        foreach (ReportComponent component in components)
        {
            if (direction == ComponentDistribution.Horizontal)
            {
                ApplyComponentBounds(component, cursor - Math.Min(component.Width, 0), component.Top, component.Width, component.Height);
                cursor += Math.Abs(component.Width) + gap;
            }
            else
            {
                ApplyComponentBounds(component, component.Left, cursor - Math.Min(component.Height, 0), component.Width, component.Height);
                cursor += Math.Abs(component.Height) + gap;
            }
        }

        MarkChanged();
    }
}
