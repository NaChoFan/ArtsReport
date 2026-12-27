using System.Globalization;
using System.Xml;

namespace ArtsReport.Export.Excel;

internal static partial class XlsxWorkbookWriter
{
    /// <summary>在创建ZIP前验证统一及逐表冻结配置，并捕获条目映射，避免导出途中重新读取调用方集合。</summary>
    /// <param name="options">本次工作簿策略；不把配置保存在共享导出器。</param>
    /// <param name="sheetCount">实际输出表数，无页面文档也含一个兜底表。</param>
    /// <param name="cancellationToken">逐条捕获时复核合作取消。</param>
    /// <returns>逐表策略快照；未配置时返回null。</returns>
    /// <exception cref="ArgumentException">工作表序号无效、条目为空或自定义字典枚举出重复键。</exception>
    private static IReadOnlyDictionary<int, XlsxFreezePaneOptions>? SnapshotWorksheetFrozenPanes(
        XlsxExportOptions options, int sheetCount, CancellationToken cancellationToken)
    {
        ValidateFrozenCounts(options.FrozenRowCount, options.FrozenColumnCount);
        if (options.WorksheetFreezePanes is null) return null;
        Dictionary<int, XlsxFreezePaneOptions> snapshot = new();
        foreach ((int number, XlsxFreezePaneOptions pane) in options.WorksheetFreezePanes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ValidateWorksheetNumber(number, sheetCount, nameof(XlsxExportOptions.WorksheetFreezePanes));
            if (pane is null)
                throw new ArgumentException("XLSX逐工作表冻结配置不能包含空条目。", nameof(XlsxExportOptions.WorksheetFreezePanes));
            ValidateFrozenCounts(pane.FrozenRowCount, pane.FrozenColumnCount, number);
            if (!snapshot.TryAdd(number, pane))
                throw new ArgumentException("XLSX逐工作表冻结配置不能重复指定同一工作表。", nameof(XlsxExportOptions.WorksheetFreezePanes));
        }
        return snapshot;
    }

    /// <summary>在分配工作簿或写出任何部件前检查显式计数，保证滚动区域的首格在 Excel 范围内。</summary>
    /// <param name="rows">原生行数；null不参与范围拒绝。</param>
    /// <param name="columns">原生列数；null不参与范围拒绝。</param>
    /// <param name="worksheetNumber">逐表覆盖的一基输出序号；null表示统一策略。</param>
    /// <exception cref="ArgumentOutOfRangeException">行列计数为负或没有剩余可滚动行列。</exception>
    private static void ValidateFrozenCounts(int? rows, int? columns, int? worksheetNumber = null)
    {
        string prefix = worksheetNumber.HasValue
            ? $"{nameof(XlsxExportOptions.WorksheetFreezePanes)}[{worksheetNumber.Value.ToString(CultureInfo.InvariantCulture)}]." : string.Empty;
        if (rows is < 0 or > 1048575)
            throw new ArgumentOutOfRangeException(prefix + nameof(XlsxExportOptions.FrozenRowCount), rows,
                "XLSX顶部冻结行数必须介于0和1048575之间，至少保留一行可滚动区域。");
        if (columns is < 0 or > 16383)
            throw new ArgumentOutOfRangeException(prefix + nameof(XlsxExportOptions.FrozenColumnCount), columns,
                "XLSX左侧冻结列数必须介于0和16383之间，至少保留一列可滚动区域。");
    }

    /// <summary>按两轴原生计数写入冻结窗格；未指定行数继续使用该页独立识别出的逻辑表头底部。</summary>
    /// <param name="writer">已进入 sheetView 的工作表 XML 写入器。</param>
    /// <param name="automaticRows">该工作表既有自动表头策略计算的原生行数。</param>
    /// <param name="requested">已选定的统一或逐表策略；null行数自动识别，null列数不冻结，不按已用区域截断。</param>
    private static void WriteFrozenPane(XmlWriter writer, int automaticRows, (int? Rows, int? Columns) requested)
    {
        int rows = requested.Rows ?? automaticRows;
        int columns = requested.Columns ?? 0;
        if (rows == 0 && columns == 0) return;

        string cell = GetCellReference(rows + 1, columns + 1);
        string activePane = rows > 0 ? (columns > 0 ? "bottomRight" : "bottomLeft") : "topRight";
        writer.WriteStartElement("pane");
        if (columns > 0) writer.WriteAttributeString("xSplit", columns.ToString(CultureInfo.InvariantCulture));
        if (rows > 0) writer.WriteAttributeString("ySplit", rows.ToString(CultureInfo.InvariantCulture));
        writer.WriteAttributeString("topLeftCell", cell);
        writer.WriteAttributeString("activePane", activePane);
        writer.WriteAttributeString("state", "frozen");
        writer.WriteEndElement();

        // 显式冻结同时把活动选择放入可滚动区域；旧的全默认输出保持原视图结构。
        if (!requested.Rows.HasValue && !requested.Columns.HasValue) return;
        writer.WriteStartElement("selection");
        writer.WriteAttributeString("pane", activePane);
        writer.WriteAttributeString("activeCell", cell);
        writer.WriteAttributeString("sqref", cell);
        writer.WriteEndElement();
    }
}
