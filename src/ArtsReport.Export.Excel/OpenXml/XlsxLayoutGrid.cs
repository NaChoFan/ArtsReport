using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Export.Excel;

/// <summary>按布局对象真实边界切分工作表，避免固定网格把相邻对象落到同一单元格。</summary>
internal sealed class XlsxLayoutGrid
{
    internal IReadOnlyList<double> Columns { get; }
    internal IReadOnlyList<double> Rows { get; }
    internal IReadOnlyList<PlacedObject> Objects { get; }

    internal XlsxLayoutGrid(ReportLayoutPage? page)
    {
        Objects = GetObjects(page).ToArray();
        SortedSet<double> columns = [0];
        SortedSet<double> rows = [0];
        foreach (PlacedObject item in Objects)
        {
            AddBounds(item.Bounds);
            if (item.Component.Content is TableLayoutContent table)
            {
                double left = item.Bounds.Left;
                foreach (double width in table.ResolveColumnWidths(item.Bounds.Width))
                {
                    left += width;
                    columns.Add(Key(left));
                }
                foreach (PlacedCell cell in GetTableCells(table, item.Bounds)) AddBounds(cell.Bounds);
                double top = item.Bounds.Top;
                foreach (TableLayoutRow row in table.Rows)
                {
                    double height = ResolveRowHeight(row.Height);
                    AddBounds(new(item.Bounds.Left, top, item.Bounds.Width, height));
                    top += height;
                }
            }
            if (item.Component.Content is TextLayoutContent { IsCellular: true } text)
                foreach (CellularTextLayoutCell cell in text.Cells) AddBounds(Offset(cell.Bounds, item.Bounds.Left, item.Bounds.Top));
            if (item.Component.Content is ZipCodeLayoutContent zip)
                foreach (var segment in zip.Segments) AddBounds(new(item.Bounds.Left + segment.Left, item.Bounds.Top + segment.Top, segment.Width, segment.Height));
        }
        Columns = SplitLargeIntervals(columns, 16384);
        Rows = SplitLargeIntervals(rows, 1048576);

        void AddBounds(LayoutRectangle bounds)
        {
            columns.Add(Key(bounds.Left)); columns.Add(Key(bounds.Right));
            rows.Add(Key(bounds.Top)); rows.Add(Key(bounds.Bottom));
        }
    }

    internal int Column(double left) => Find(Columns, left);
    internal int Row(double top) => Find(Rows, top);

    /// <summary>将内嵌复选框转为带状态符号的独立文字图层，供 XLSX 和 ODS 共用。普通文本沿用准备快照。</summary>
    /// <param name="component">已定位且通过输出筛选的单元格子对象。</param>
    /// <returns>用于绘图的文本组件，不修改布局文档或给原生单元格重复赋值。</returns>
    internal static LayoutComponent CellOverlay(LayoutComponent component)
    {
        if (component.Content is TextLayoutContent { IsCellular: false }) return component;
        if (component.Content is not CheckBoxLayoutContent check)
            throw new InvalidOperationException($"单元格内嵌对象“{component.SourceName}”仅支持普通文本和复选框。");
        // 小于默认行高的复选框会被 Office 裁掉，按实际边长限制符号及说明的字号。
        double side = Math.Min(component.Bounds.Width, component.Bounds.Height);
        double maxSize = Math.Max(1, LayoutUnitConverter.MillimetersToPoints(side) / 1.2);
        return new()
        {
            Bounds = component.Bounds, Background = component.Background, Foreground = check.CheckColor,
            FontFamily = component.FontFamily, FontSize = Math.Min(component.FontSize ?? 11, maxSize),
            Bold = component.Bold, Italic = component.Italic,
            BorderLines = component.BorderLines, BorderColor = component.BorderColor, BorderWidth = component.BorderWidth,
            Content = new TextLayoutContent
            {
                Text = CheckBoxSymbolFormatter.GetSymbol(check) + (check.Text.Length > 0 ? " " + check.Text : string.Empty),
                HorizontalAlignment = check.Text.Length == 0 ? TextHorizontalAlignment.Center : TextHorizontalAlignment.Left,
                VerticalAlignment = TextVerticalAlignment.Center, WordWrap = false,
            },
        };
    }

    /// <summary>找出需绘图的普通文本：重叠或固定毫米行高；Excel原生单元格无法表达逐行绝对间距，不能静默换成字体默认行距。</summary>
    internal static HashSet<PlacedObject> FindDrawingTexts(IEnumerable<PlacedObject> objects, bool includeRichText = false)
    {
        HashSet<PlacedObject> result = [];
        List<PlacedObject> active = [];
        foreach (PlacedObject item in objects.Where(item => (item.Component.Content is TextLayoutContent { IsCellular: false }
                     or PictureLayoutContent or ChartLayoutContent or ShapeLayoutContent or BarcodeLayoutContent
                     || includeRichText && item.Component.Content is RichTextLayoutContent { IsRtf: true, ConvertRichText: true }
                     || item.Component.Content is TableLayoutContent padded && padded.Rows.SelectMany(row => row.Cells).Any(cell => cell.Padding is not null))
                     && item.Bounds.Width > 0 && item.Bounds.Height > 0).OrderBy(item => item.Bounds.Left))
        {
            if (item.Component.Content is TextLayoutContent { FixedLineHeight: > 0 }) result.Add(item);
            active.RemoveAll(previous => previous.Bounds.Right <= item.Bounds.Left);
            foreach (PlacedObject previous in active)
            {
                if (previous.Bounds.Top >= item.Bounds.Bottom || previous.Bounds.Bottom <= item.Bounds.Top) continue;
                if (previous.Component.Content is TextLayoutContent) result.Add(previous);
                if (item.Component.Content is TextLayoutContent) result.Add(item);
            }
            active.Add(item);
        }
        return result;
    }

    /// <summary>把长空隙和大矩形分成安全物理段；100mm 在固定字体下同时低于 409pt 行高和 255 字符列宽限制。</summary>
    private static IReadOnlyList<double> SplitLargeIntervals(SortedSet<double> boundaries, int maximumCells)
    {
        if (boundaries.Count > maximumCells + 1) throw TooManyBoundaries();
        List<double> result = [boundaries.Min];
        double previous = boundaries.Min;
        foreach (double end in boundaries.Skip(1))
        {
            double span = end - previous;
            double count = Math.Max(1, Math.Ceiling(span / 100));
            // 在转换整数和分配内存前拒绝恶意巨大坐标，不靠溢出或内存耗尽来终止。
            if (!double.IsFinite(count) || count > maximumCells + 1 - result.Count) throw TooManyBoundaries();
            int segments = (int)count;
            for (int index = 1; index < segments; index++) result.Add(Key(previous + span * index / segments));
            result.Add(end);
            previous = end;
        }
        return result;
    }

    private static InvalidOperationException TooManyBoundaries() =>
        new("报表几何边界超过 XLSX 最大行列数，请减少页面对象或拆分报表。");
    /// <summary>未声明有效行高的旧布局使用 8mm；几何网格与冻结范围必须共享此回退。</summary>
    internal static double ResolveRowHeight(double height) => double.IsFinite(height) && height > 0 ? height : 8;
    private static double Key(double value) => Math.Round(double.IsFinite(value) ? Math.Max(0, value) : 0, 6);
    private static int Find(IReadOnlyList<double> values, double value)
    {
        double key = Key(value);
        int low = 0, high = values.Count - 1;
        while (low <= high)
        {
            int middle = low + (high - low) / 2;
            if (values[middle] == key) return middle + 1;
            if (values[middle] < key) low = middle + 1;
            else high = middle - 1;
        }
        throw new InvalidOperationException("XLSX 布局边界未登记。");
    }

    /// <summary>绘制、样式和包部件发现必须使用同一可见叶节点遍历，不能漏掉容器后代。</summary>
    internal static IEnumerable<PlacedObject> GetObjects(ReportLayoutPage? page) =>
        page is null ? [] : Flatten(page.Bands.SelectMany(band => band.Components), 0, 0);

    private static IEnumerable<PlacedObject> Flatten(IEnumerable<LayoutComponent> components, double left, double top)
    {
        foreach (LayoutComponent component in components.Where(item => item.IsVisible))
        {
            LayoutRectangle bounds = Offset(component.Bounds, left, top);
            if (component.Content is ContainerLayoutContent or SubreportLayoutContent { ExpandedComponents.Count: > 0 })
            {
                foreach (PlacedObject child in Flatten(component.GetChildren(), bounds.Left, bounds.Top)) yield return child;
            }
            else yield return new(component, bounds);
        }
    }

    internal static LayoutRectangle Offset(LayoutRectangle bounds, double left, double top) =>
        new(left + bounds.Left, top + bounds.Top, bounds.Width, bounds.Height);

    /// <summary>按逻辑行列占位还原每个表格单元格的毫米矩形，跨行与跨列共用同一几何计算。</summary>
    internal static IEnumerable<PlacedCell> GetTableCells(TableLayoutContent table, LayoutRectangle bounds)
    {
        IReadOnlyList<double> widths = table.ResolveColumnWidths(bounds.Width);
        double[] x = new double[widths.Count + 1]; x[0] = bounds.Left;
        for (int index = 0; index < widths.Count; index++) x[index + 1] = x[index] + widths[index];
        int rowCount = table.Rows.Count;
        for (int row = 0; row < table.Rows.Count; row++)
            foreach (TableLayoutCell cell in table.Rows[row].Cells) rowCount = Math.Max(rowCount, row + Math.Max(1, cell.RowSpan));
        double[] y = new double[rowCount + 1]; y[0] = bounds.Top;
        for (int row = 0; row < rowCount; row++)
        {
            double height = row < table.Rows.Count ? table.Rows[row].Height : 8;
            y[row + 1] = y[row] + ResolveRowHeight(height);
        }
        HashSet<(int Row, int Column)> occupied = [];
        for (int row = 0; row < table.Rows.Count; row++)
        {
            int column = 0;
            foreach (TableLayoutCell cell in table.Rows[row].Cells)
            {
                while (occupied.Contains((row, column))) column++;
                int columnSpan = Math.Max(1, cell.ColumnSpan), rowSpan = Math.Max(1, cell.RowSpan);
                yield return new(cell, new(x[column], y[row], x[column + columnSpan] - x[column], y[row + rowSpan] - y[row]), table.IsHeaderRow(row));
                for (int r = row; r < row + rowSpan; r++)
                    for (int c = column; c < column + columnSpan; c++) occupied.Add((r, c));
                column += columnSpan;
            }
        }
    }

    internal sealed record PlacedObject(LayoutComponent Component, LayoutRectangle Bounds);
    internal sealed record PlacedCell(TableLayoutCell Cell, LayoutRectangle Bounds, bool IsHeader);
}
