using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State.Wizard;
using ArtsReport.Layout.Tables.ManualBuild;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>表格属性面板的临时配置。用户提交前，切换模式或勾选字段不会改变当前报表。</summary>
internal sealed class DynamicTableDraft
{
    /// <summary>当前向导面向的表格，撤销或切换文档后不按名称重新匹配。</summary>
    internal TableObject Table { get; }

    /// <summary>复用报表向导的字段发现与排序能力，只检查数据字典或已嵌入的 JSON。</summary>
    internal ReportWizardModel Fields { get; }

    /// <summary>生成方式，限制为逐行、逐列、字典、乘法或指定顺序。</summary>
    internal string Mode { get; set; } = "Rows";

    /// <summary>是否保留当前模型中的样式、格内对象与字段表达式。</summary>
    internal bool KeepGrid { get; set; }

    /// <summary>手工布局中逐条重复的行号或列号，从一开始。</summary>
    internal int Body { get; set; } = 2;

    /// <summary>汇总选择。空值不生成，星号统计条数，字段名对该列求和。</summary>
    internal string Total { get; set; } = "";

    /// <summary>需要在同一张表内分组时指定的主表。留空时仅使用外部数据带的关系。</summary>
    internal string Master { get; set; } = "";

    /// <summary>逐条换页的字符串字段名，留空不按数据换页。</summary>
    internal string BreakField { get; set; } = "";

    /// <summary>与换页字段精确比较的原文，不解释运算符。</summary>
    internal string BreakValue { get; set; } = "";

    /// <summary>按字段生成的结果超过纸宽时允许按比例缩小。</summary>
    internal bool Fit { get; set; } = true;

    /// <summary>乘法表的最大行因数。</summary>
    internal int FactorsDown { get; set; } = 9;

    /// <summary>乘法表的最大列因数。</summary>
    internal int FactorsAcross { get; set; } = 9;

    /// <summary>用逗号分隔的设计行序号，从一开始，可以重复。</summary>
    internal string Rows { get; set; }

    /// <summary>用逗号分隔的设计列序号，从一开始，可以重复。</summary>
    internal string Columns { get; set; }

    /// <summary>初始化选区中的表格，已有向导计划默认只维护重复规则。</summary>
    /// <param name="report">提供当前的数据字典和表格计划。</param>
    /// <param name="table">当前设计表格。</param>
    internal DynamicTableDraft(ReportDocument report, TableObject table)
    {
        Table = table;
        Fields = new(report);
        Rows = string.Join(",", Enumerable.Range(1, table.Rows.Count));
        Columns = string.Join(",", Enumerable.Range(1, table.Columns.Count));
        if (!DynamicTableRules.TryRead(report, out var plans) || !plans.TryGetValue(table.Name, out var plan)) return;
        KeepGrid = true;
        if (plan.Counters is not null)
        {
            Mode = "Product";
            FactorsDown = plan.Rows.Count - 2;
            FactorsAcross = plan.Columns.Count - 1;
        }
        else if (plan.Source is null)
        {
            Mode = "Indices";
            Rows = string.Join(",", plan.Rows.Select(index => index + 1));
            Columns = string.Join(",", plan.Columns.Select(index => index + 1));
        }
        else
        {
            if (Fields.Sources.FirstOrDefault(item => item.Name == (plan.Detail ?? plan.Source)) is { } source) Fields.Choose(source);
            if (plan.Detail is not null) Master = plan.Source;
            Mode = plan.FieldCells is not null ? "Fields" : plan.ByColumn ? "Columns" : "Rows";
            Body = plan.Body + 1;
            Fit = plan.FitToPage;
            BreakField = plan.Break?.Field ?? "";
            BreakValue = plan.Break?.Value ?? "";
        }
    }

    /// <summary>校验所有用户输入并在独立的临时表格中组装设计行列。失败时保持原表和撤销栈不变。</summary>
    /// <param name="report">用于重新确认选择的数据源和字段。</param>
    /// <param name="band">提供可选的主表数据上下文。</param>
    /// <param name="plan">供布局解析器核对的生成声明。</param>
    /// <param name="grid">需要替换的行列。保留原设计时为空。</param>
    /// <returns>第一条错误提示，空字符串表示校验通过。</returns>
    internal string Prepare(ReportDocument report, ReportBand band, out ManualTablePlan plan, out TableObject? grid)
    {
        plan = new();
        grid = null;
        if (Mode == "Indices")
        {
            if (!ReadAxis(Rows, Table.Rows.Count, plan.Rows) || !ReadAxis(Columns, Table.Columns.Count, plan.Columns)
                || (long)plan.Rows.Count * plan.Columns.Count > ManualTableExpansion.MaximumCells)
                return "按顺序填入已有的行号和列号，从 1 开始，展开后不能超过 25 万格。";
            return "";
        }
        if (Mode == "Product")
        {
            if (FactorsAcross is < 1 or > 100 || FactorsDown is < 1 or > 100) return "乘法表的两个因数上限均需在 1 到 100 之间。";
            plan.Counters = ("factor", "step");
            plan.Rows.AddRange([0, 1]);
            plan.Rows.AddRange(Enumerable.Repeat(2, FactorsDown));
            plan.Columns.Add(0);
            plan.Columns.AddRange(Enumerable.Repeat(1, FactorsAcross));
            if (!KeepGrid) grid = Products();
            else if (Table.Rows.Count != 3 || Table.Columns.Count != 2) return "乘法表需要三行两列，请取消保留现有设计以自动生成。";
            return "";
        }
        if (Mode is not ("Rows" or "Columns" or "Fields")) return "请选择有效的表格生成方式。";
        if (Fields.Source is not { Enabled: true } source || !report.DataSources.Contains(source)
            || !ReportFieldReference.CanQualifySource(source.Name) || !SafeLiteral(source.Name))
            return "请先在数据面板添加并启用数据源，名称需可用作字段前缀。";
        plan.Source = source.Name;
        if (band.Kind == ReportBandKind.Data && !string.IsNullOrWhiteSpace(band.DataSourceName))
        {
            if (source.Name == band.DataSourceName || !SafeLiteral(band.DataSourceName)
                || report.DataRelations.Count(r => r.Enabled && r.ParentDataSourceName == band.DataSourceName && r.ChildDataSourceName == source.Name) != 1)
                return "当前数据带已绑定主表。请选择存在唯一启用关系的从表，或将表格放到未绑定的数据带。";
            plan.Parent = band.DataSourceName;
        }
        if (Mode == "Fields")
        {
            if (!source.Fields.Any(field => field.Enabled)) return "按字典展开需要在数据面板为此源声明字段。";
            if (!KeepGrid) grid = DictionaryGrid();
            var design = grid ?? Table;
            if (design.Columns.Count != 1 || design.Rows.Count != 2 || design.Rows[0].Cells.FirstOrDefault()?.Name is not { Length: > 0 } header
                || design.Rows[1].Cells.FirstOrDefault()?.Name is not { Length: > 0 } body)
                return "按字典展开需要两行一列，且标题格和明细格都有名称。可取消保留现有设计以自动生成。";
            plan.FieldCells = (header, body);
            plan.FitToPage = Fit;
            return "";
        }
        plan.ByColumn = Mode == "Columns";
        string? masterHeader = null;
        if (Master.Length != 0 && !plan.ByColumn)
        {
            var relations = report.DataRelations.Where(relation => relation.Enabled && relation.ParentDataSourceName == Master
                && relation.ChildDataSourceName == source.Name).ToList();
            if (plan.Parent is not null || Master == source.Name || !SafeLiteral(Master) || !ReportFieldReference.CanQualifySource(Master)
                || !report.DataSources.Any(item => item.Name == Master && item.Enabled) || relations.Count != 1)
                return "表内主从分组需要未绑定的数据带和唯一的主从关系，请检查数据面板。";
            string key = relations[0].ParentColumns.Split(',')[0].Trim();
            if (key.Length == 0 || key.Any(c => !char.IsLetterOrDigit(c) && c != '_')) return "请先配置有效的主表关联字段。";
            masterHeader = DesignerExpressionCatalog.FieldReference(Master, key);
            plan.Source = Master;
            plan.Detail = source.Name;
        }
        ReportWizardModel current = new(report);
        current.Choose(source);
        if (BreakField.Length != 0)
        {
            if (!current.Available.Contains(BreakField) || !SafeLiteral(BreakValue))
                return "换页条件需要有效的字段，匹配值不能包含换行、双引号或反斜杠。";
            plan.Break = (BreakField, BreakValue);
        }
        if (!KeepGrid)
        {
            if (Fields.Selected.Count is < 1 or > 64 || Fields.Selected.Any(field => !current.Available.Contains(field))
                || Total is not ("" or "*") && !Fields.Selected.Contains(Total))
                return "请选择 1 至 64 个有效字段，合计字段也需在选区中。";
            grid = Records(plan.ByColumn);
            if (masterHeader is not null)
                grid.Rows.Insert(0, new TableRow
                {
                    Height = 10,
                    Cells = [new TableCell { Name = $"{Table.Name}_Master", Expression = masterHeader, ColumnSpan = grid.Columns.Count,
                        Bold = true, Background = "#CEE0F2", VerticalAlignment = TextVerticalAlignment.Center }],
                });
        }
        int count = plan.ByColumn ? (grid ?? Table).Columns.Count : (grid ?? Table).Rows.Count;
        plan.Body = KeepGrid ? Body - 1 : masterHeader is null ? 1 : 2;
        if (plan.Body < 0 || plan.Body >= count || plan.ByColumn && plan.Body == 0)
            return "请选择实际存在的明细行或明细列。按列展开的首列需保留为标题。";
        if (masterHeader is not null)
        {
            if (plan.Body < 1) return "主从表第一行用作主记录标题，请选择后续行作为明细。";
            plan.Prefix.Add(0);
            plan.DetailHeaders.AddRange(Enumerable.Range(1, plan.Body - 1));
            if (grid is not null) grid.HeaderRowCount = 0;
        }
        else plan.Prefix.AddRange(Enumerable.Range(0, plan.Body));
        plan.Suffix.AddRange(Enumerable.Range(plan.Body + 1, count - plan.Body - 1));
        return "";
    }

    /// <summary>限制数据文字为普通无转义常量，防止模板字段改变生成声明的语法结构。</summary>
    /// <param name="value">字段值或数据源名称。</param>
    /// <returns>文本不超过 256 个字符且不含转义或控制字符时为真。</returns>
    private static bool SafeLiteral(string value) => value.Length <= 256
        && !value.Any(c => c is '"' or '\\' or '\u2028' or '\u2029' || char.IsControl(c));

    /// <summary>将界面上的一基序号转换为按输入顺序排列的零基设计索引。</summary>
    /// <param name="input">逗号分隔的行号或列号。</param>
    /// <param name="limit">设计中相应轴的长度。</param>
    /// <param name="axis">接收转换结果的空列表。</param>
    /// <returns>不含缺项、越界数字及超长指令时为真。</returns>
    private static bool ReadAxis(string input, int limit, List<int> axis)
    {
        if (input.Length > 8192) return false;
        foreach (string item in input.Split([',', '，'], StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(item, out int index) || index < 1 || index > limit) return false;
            axis.Add(index - 1);
        }
        return axis.Count > 0;
    }

    /// <summary>按选择顺序生成标题、字段表达式及可选合计，横排使用同一组逻辑单元格转置。</summary>
    /// <param name="byColumn">为真时每条记录占用一列。</param>
    /// <returns>独立的新表格行列，供一次性写入目标表。</returns>
    private TableObject Records(bool byColumn)
    {
        int size = Total.Length == 0 ? 2 : 3;
        var grid = CreateGrid(byColumn ? Fields.Selected.Count : size, byColumn ? size : Fields.Selected.Count, byColumn ? 36 : Math.Max(18, Table.Width / Fields.Selected.Count));
        grid.HeaderRowCount = byColumn ? 0 : 1;
        grid.HeaderColumnCount = byColumn ? 1 : 0;
        for (int i = 0; i < Fields.Selected.Count; i++)
        {
            string field = Fields.Selected[i];
            TableCell header = byColumn ? grid.Rows[i].Cells[0] : grid.Rows[0].Cells[i];
            TableCell value = byColumn ? grid.Rows[i].Cells[1] : grid.Rows[1].Cells[i];
            header.Text = Fields.Caption(field);
            header.AllowExpressions = false;
            header.Bold = true;
            header.Background = "#E5EFFA";
            value.Expression = DesignerExpressionCatalog.FieldReference(Fields.Source!.Name, field);
            if (size == 2) continue;
            TableCell total = byColumn ? grid.Rows[i].Cells[2] : grid.Rows[2].Cells[i];
            total.Bold = true;
            total.Background = "#F1F5F9";
            if (Total == field) total.Expression = $"[Sum({value.Name})]";
            else if (i == 0 && Total == "*") total.Expression = $"[Count({value.Name})]";
            else if (i == 0) total.Text = "合计";
        }
        return grid;
    }

    /// <summary>构造只含一列样式的动态字段表，输出时由数据字典决定列数及标题。</summary>
    /// <returns>带有可选自动列宽的两行设计。</returns>
    private TableObject DictionaryGrid()
    {
        var grid = CreateGrid(2, 1, 35);
        grid.HeaderRowCount = 1;
        grid.Columns[0].AutoSize = true;
        grid.Rows[0].Cells[0].Text = "字段标题";
        grid.Rows[0].Cells[0].Bold = true;
        grid.Rows[1].Cells[0].Text = "记录值";
        return grid;
    }

    /// <summary>创建乘法表表头、行列计数器和乘积表达式。行列范围在受限迭代中处理。</summary>
    /// <returns>两列三行的设计格。</returns>
    private TableObject Products()
    {
        var grid = CreateGrid(3, 2, 15);
        grid.HeaderRowCount = 2;
        grid.HeaderColumnCount = 1;
        grid.Rows[0].Cells.RemoveAt(1);
        grid.Rows[0].Cells[0].ColumnSpan = 2;
        grid.Rows[0].Cells[0].Text = "乘法表";
        grid.Rows[1].Cells[0].Text = "×";
        grid.Rows[1].Cells[1].Expression = "[factor]";
        grid.Rows[2].Cells[0].Expression = "[step]";
        grid.Rows[2].Cells[1].Expression = "[factor * step]";
        return grid;
    }

    /// <summary>创建带表内稳定名称的矩形设计格，便于聚合引用和字典字段定位。</summary>
    /// <param name="rows">设计行数。</param>
    /// <param name="columns">设计列数。</param>
    /// <param name="width">单列毫米宽度。</param>
    /// <returns>占用独立对象树的设计布局。</returns>
    private TableObject CreateGrid(int rows, int columns, double width)
    {
        TableObject grid = new();
        for (int x = 0; x < columns; x++) grid.Columns.Add(new() { Name = $"{Table.Name}_Col{x + 1}", Width = width });
        for (int y = 0; y < rows; y++)
        {
            TableRow row = new() { Height = 10 };
            for (int x = 0; x < columns; x++) row.Cells.Add(new()
            {
                Name = $"{Table.Name}_R{y + 1}C{x + 1}", BorderLines = ReportBorderLines.All,
                VerticalAlignment = TextVerticalAlignment.Center, HorizontalAlignment = TextHorizontalAlignment.Center,
            });
            grid.Rows.Add(row);
        }
        return grid;
    }
}
