using System.Globalization;
using System.Xml.Linq;
using static ArtsReport.Export.Excel.OpenDocument.OdsNamespaces;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>ODS的Calc视图配置：先捕获合法计数，再生成标准ODF设置容器，不影响原生单元格或纸张。</summary>
internal static class OdsViewSettings
{
    private static readonly XNamespace Config = "urn:oasis:names:tc:opendocument:xmlns:config:1.0";

    /// <summary>按实际输出序号捕获两轴策略；即使统一值被覆盖也先验证，不静默吞掉无效配置。</summary>
    /// <param name="options">单次格式选项。</param>
    /// <param name="sheetCount">包含空文档兜底表的实际输出表数。</param>
    /// <param name="token">逐条捕获合作取消。</param>
    /// <returns>与实际输出表一一对应的不可变计数快照。</returns>
    internal static OdsFrozenPane[] Snapshot(OdsExportOptions options, int sheetCount, CancellationToken token)
    {
        OdsFrozenPane uniform = Validate(options.FrozenRowCount, options.FrozenColumnCount, "");
        OdsFrozenPane[] panes = new OdsFrozenPane[sheetCount]; Array.Fill(panes, uniform);
        if (options.WorksheetFreezePanes is null) return panes;
        HashSet<int> seen = [];
        foreach ((int number, OdsFreezePaneOptions? entry) in options.WorksheetFreezePanes)
        {
            token.ThrowIfCancellationRequested();
            if (number < 1 || number > sheetCount)
                throw new ArgumentOutOfRangeException(nameof(OdsExportOptions.WorksheetFreezePanes), number,
                    "ODS工作表序号必须从1开始并指向本次实际输出工作表。");
            if (entry is null || !seen.Add(number))
                throw new ArgumentException("ODS逐表冻结不能包含空条目或重复序号。", nameof(OdsExportOptions.WorksheetFreezePanes));
            string prefix = $"{nameof(OdsExportOptions.WorksheetFreezePanes)}[{number.ToString(CultureInfo.InvariantCulture)}].";
            panes[number - 1] = Validate(entry.FrozenRowCount, entry.FrozenColumnCount, prefix);
        }
        return panes;
    }

    /// <summary>验证与当前电子表格网格一致的行列上限，至少留下一个可滚动单元格；不按使用区域截断。</summary>
    /// <param name="rows">指定行数。</param>
    /// <param name="columns">指定列数。</param>
    /// <param name="prefix">可为空的逐表异常路径。</param>
    /// <returns>可安全序列化的计数。</returns>
    private static OdsFrozenPane Validate(int rows, int columns, string prefix)
    {
        if (rows < 0 || rows > 1048575)
            throw new ArgumentOutOfRangeException(prefix + nameof(OdsExportOptions.FrozenRowCount), rows, "ODS冻结行数必须介于0与1048575之间。");
        if (columns < 0 || columns > 16383)
            throw new ArgumentOutOfRangeException(prefix + nameof(OdsExportOptions.FrozenColumnCount), columns, "ODS冻结列数必须介于0与16383之间。");
        return new(rows, columns);
    }

    /// <summary>只在至少一表冻结时创建settings.xml；逐表记录与实际table:name一致，未冻结表显式模式0。</summary>
    /// <param name="sheets">已经规划的输出表。</param>
    /// <param name="panes">已验证的单次快照。</param>
    /// <param name="token">逐表合作取消。</param>
    /// <returns>ODF设置部件根，全部不冻结则为null，保留旧默认包结构。</returns>
    internal static XElement? Build(IReadOnlyList<OdsWorksheet> sheets, IReadOnlyList<OdsFrozenPane> panes, CancellationToken token)
    {
        if (!panes.Any(pane => pane.IsFrozen)) return null;
        XElement tables = new(Config + "config-item-map-named", new XAttribute(Config + "name", "Tables"));
        for (int index = 0; index < sheets.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            tables.Add(Sheet(sheets[index].Name, panes[index]));
        }
        XElement root = Root("document-settings");
        root.Add(new XAttribute(XNamespace.Xmlns + "config", Config), new XAttribute(XNamespace.Xmlns + "ooo", "http://openoffice.org/2004/office"),
            new XElement(Office + "settings", new XElement(Config + "config-item-set", new XAttribute(Config + "name", "ooo:view-settings"),
                new XElement(Config + "config-item-map-indexed", new XAttribute(Config + "name", "Views"),
                    new XElement(Config + "config-item-map-entry", Item("ViewId", "string", "view1"), tables, Item("ActiveTable", "string", sheets[0].Name))))));
        return root;
    }

    /// <summary>Calc固定模式2的位置以零基行列计数表达；无纵向分割时只有下区域，因此仅列冻结活动区域也为下右3。</summary>
    /// <param name="name">原生工作表名。</param>
    /// <param name="pane">本表计数。</param>
    /// <returns>Calc逐表视图项，不复用XLSX的pane/selection语义。</returns>
    private static XElement Sheet(string name, OdsFrozenPane pane) => new(Config + "config-item-map-entry", new XAttribute(Config + "name", name),
        Item("CursorPositionX", "int", pane.Columns), Item("CursorPositionY", "int", pane.Rows),
        Item("HorizontalSplitMode", "short", pane.Columns == 0 ? 0 : 2), Item("VerticalSplitMode", "short", pane.Rows == 0 ? 0 : 2),
        Item("HorizontalSplitPosition", "int", pane.Columns), Item("VerticalSplitPosition", "int", pane.Rows),
        Item("ActiveSplitRange", "short", pane.Columns == 0 ? 2 : 3),
        Item("PositionLeft", "int", 0), Item("PositionRight", "int", pane.Columns), Item("PositionTop", "int", 0), Item("PositionBottom", "int", pane.Rows));

    /// <summary>统一设置项的名称、规范类型与不受区域影响的XML值。</summary>
    /// <param name="name">Calc已公开的视图设置名。</param>
    /// <param name="type">ODF设置基础类型。</param>
    /// <param name="value">字符串或整数，XElement按XML规则序列化。</param>
    /// <returns>标准config-item。</returns>
    private static XElement Item(string name, string type, object value) => new(Config + "config-item",
        new XAttribute(Config + "name", name), new XAttribute(Config + "type", type), value);
}
