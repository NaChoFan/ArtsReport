using System.Data;
using System.Globalization;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Scripting;
using ArtsReport.Scripting.DisplayRules;

namespace ArtsReport.Tests.Scripting;

/// <summary>仅使用盘点合成样例和内存数据，验证默认准备流程中的原生显示规则与脚本隔离。</summary>
public sealed class NativeDisplayRuleTests
{
    /// <summary>单行、重复键与多类合计分别检查。缺失汇总不回退成总量，未绑定事件的总量仍正常输出。</summary>
    /// <param name="many">是否提供有重复键和负值的多行。</param>
    /// <param name="reopen">是否在验证前从保存结果重新加载。</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SubtotalsRespectBreakAndMissingTotals(bool many, bool reopen)
    {
        using Report report = await LoadAsync();
        string code = report.Document.ScriptCode;
        if (reopen)
        {
            string saved = await report.SaveContentAsync("roundtrip.frx");
            Assert.Contains("BeforePrintEvent=\"ShowTotals\"", saved);
            Assert.Contains("AfterDataEvent=\"MarkMode\"", saved);
            Assert.Contains("Text=\"[Units]\"", saved);
            await report.LoadFromStringAsync(saved, "roundtrip.frx");
        }
        DataTable table = CreateTable();
        table.Rows.Add(" East ", 12.25m, "out", "AA");
        if (many)
        {
            table.Rows.Add("East", 10m);
            table.Rows.Add("North", 20m);
            table.Rows.Add("North", 5m);
            table.Rows.Add("South", -3m);
            table.Rows.Add("West", 29.25m);
        }
        var items = await PrepareAsync(report, table);
        Assert.Equal("12.25", Text(items, "First"));
        Assert.Equal(many ? "51.25" : "", Text(items, "Combined"));
        Assert.Equal(many ? "73.50" : "12.25", Text(items, "Counted"));
        Assert.Equal("", Text(items, "Missing"));
        Assert.Equal(many ? "合计 73.5" : "合计 12.25", Text(items, "Whole"));
        Assert.Equal(code, report.Document.ScriptCode);
        Assert.False(report.AllowScriptExecution);
        Assert.Null(report.InvokeMethod("ReadOrZero", ["Units"]));
    }

    /// <summary>两组表格内复选框分别比较当前字段和清理后的分类，未知值进入默认分支。</summary>
    /// <param name="mode">出入库方向，可以为空。</param>
    /// <param name="grade">可能带换行、全角空格或未知内容的等级。</param>
    /// <param name="expected">依次表示六个框的选中状态。</param>
    [Theory]
    [InlineData(" out ", " A\r\n　A ", "011000")]
    [InlineData("in", "BB", "100100")]
    [InlineData("IN", "CC", "000010")]
    [InlineData(null, null, "000001")]
    [InlineData("?", "aa", "000001")]
    public async Task TableChecksUseOrdinalValuesAndDefaultCase(string? mode, string? grade, string expected)
    {
        using Report report = await LoadAsync();
        DataTable table = CreateTable();
        table.Rows.Add("East", 0m, mode, grade);
        var items = await PrepareAsync(report, table);
        var checks = items.Where(item => item.IsTableCellComponent).Select(item => Assert.IsType<CheckBoxLayoutContent>(item.Content));
        Assert.Equal(expected, string.Concat(checks.Select(check => check.IsChecked ? '1' : '0')));
        Assert.Equal("", Text(items, "First"));
        Assert.Equal("", Text(items, "Counted"));
    }

    /// <summary>同一报表重新准备时，首条空值必须终止查找，负小计保留符号，非正命名汇总留空。</summary>
    [Fact]
    public async Task ReprepareDoesNotRetainOldValues()
    {
        using Report report = await LoadAsync();
        DataTable first = CreateTable();
        first.Rows.Add("East", 1m);
        Assert.Equal("1.00", Text(await PrepareAsync(report, first), "First"));
        DataTable second = CreateTable();
        second.Rows.Add("East", DBNull.Value);
        second.Rows.Add("East", 3m);
        second.Rows.Add("West", -10m);
        var items = await PrepareAsync(report, second);
        Assert.Equal("", Text(items, "First"));
        Assert.Equal("-10.00", Text(items, "Combined"));
        Assert.Equal("", Text(items, "Counted"));
    }

    /// <summary>无格式的原生汇总名称不保留累加附带的尾零。显式精度、字段原值和汇总存储保留各自语义。</summary>
    /// <param name="raw">精确十进制输入，包含极小值或接近上限的数。</param>
    /// <param name="expected">直接插入正文时的常规显示。</param>
    [Theory]
    [InlineData("73.50", "73.5")]
    [InlineData("0.00", "0")]
    [InlineData("-1024.000", "-1024")]
    [InlineData("0.0000000000000000000000000001", "0.0000000000000000000000000001")]
    [InlineData("7922816251426433759354395033.5", "7922816251426433759354395033.5")]
    public void BareTotalDoesNotAlterFieldScaleOrPrecision(string raw, string expected)
    {
        decimal amount = decimal.Parse(raw, CultureInfo.InvariantCulture);
        ReportDataRow row = new();
        row.Set("Quantity", amount);
        ExpressionEvaluationOptions options = new() { ExecutionContext = new() { CurrentRow = row } };
        options.ExecutionContext.SetTotalValue("Quantity", amount);
        BasicReportExpressionEvaluator evaluator = new();
        decimal total = Assert.IsType<decimal>(evaluator.Evaluate("[Quantity]", options));
        Assert.Equal(amount, total);
        Assert.Equal(expected, total.ToString(CultureInfo.InvariantCulture));
        Assert.Equal(raw, Assert.IsType<decimal>(evaluator.Evaluate("[Fields.Quantity]", options)).ToString(CultureInfo.InvariantCulture));
        Assert.Equal(raw, Assert.IsType<decimal>(evaluator.Evaluate("[Totals.Quantity]", options)).ToString(CultureInfo.InvariantCulture));
        Assert.Equal(amount.ToString("N2", CultureInfo.CurrentCulture), evaluator.Evaluate("FormatNumber([Quantity], 2)", options));
    }

    /// <summary>分类来自未被数据带遍历的独立表。游标应扫描该表，不得跳过非法首条、改变主带或污染命名汇总。</summary>
    [Fact]
    public async Task IndependentSourceIsReadWithoutMovingTheDetailCursor()
    {
        using Report report = await LoadAsync();
        report.Document.DataSources.Add(new ReportDataSource
        {
            Name = "区域", ReferenceName = "Data.区域", Source = "区域",
            Fields = [new() { Name = "位置" }, new() { Name = "结存" }],
        });
        report.Document.ScriptCode = report.Document.ScriptCode
            .Replace("GetDataSource(\"Stock\")", "GetDataSource(\"区域\")", StringComparison.Ordinal)
            .Replace("Stock.Zone", "区域.位置", StringComparison.Ordinal)
            .Replace("Stock.Amount", "区域.结存", StringComparison.Ordinal);
        DataTable balances = new("区域");
        balances.Columns.Add("位置");
        balances.Columns.Add("结存");
        balances.Rows.Add("east", "999");
        balances.Rows.Add("East", "非法");
        balances.Rows.Add("East", "1");
        balances.Rows.Add("North", "40.5");
        balances.Rows.Add("West", "-3.75");
        balances.Rows.Add("South", DBNull.Value);
        using DataSet data = new();
        data.Tables.Add(balances);
        report.RegisterData(data, "Data", true);
        DataTable details = CreateTable();
        details.Rows.Add("East", 100m, "in", "BB");
        var items = await PrepareAsync(report, details);
        Assert.Equal("", Text(items, "First"));
        Assert.Equal("36.75", Text(items, "Combined"));
        Assert.Equal("East", Text(items, "Zone"));
        Assert.Equal("100.00", Text(items, "Counted"));
    }

    /// <summary>将合成表格放到明细带，确认同一组件随行重新计算，并且不向后续行写入前一行的勾选值。</summary>
    [Fact]
    public async Task CheckRulesAreBoundToEachRowAndNotTheModel()
    {
        using Report report = await LoadAsync();
        var bands = Assert.Single(report.Document.Pages).Bands;
        var title = Assert.Single(bands, band => band.Kind == ReportBandKind.ReportTitle);
        var table = Assert.IsType<TableObject>(Assert.Single(title.Components));
        title.Components.Clear();
        Assert.Single(bands, band => band.Kind == ReportBandKind.Data).Components.Add(table);
        DataTable details = CreateTable();
        details.Rows.Add("A", 0m, "in", "BB");
        details.Rows.Add("B", 0m, "out", "unknown");
        var items = await PrepareAsync(report, details);
        Assert.Equal("100100010001", string.Concat(items.Select(item => item.Content).OfType<CheckBoxLayoutContent>()
            .Select(check => check.IsChecked ? '1' : '0')));
        Assert.All(table.Rows[0].Cells[0].Components.OfType<CheckBoxObject>(), check => Assert.True(check.IsChecked));
    }

    /// <summary>一个事件批量覆盖多个相同的占位表达式，声明缺失的分类必须全部为空，独立合计只出现一次。</summary>
    [Fact]
    public async Task MissingNamedTotalsDoNotRepeatWholeAmount()
    {
        const int count = 18;
        var indexes = Enumerable.Range(1, count);
        string reads = string.Join("\n", indexes.Select(i => $"decimal part{i} = ReadOrZero(\"Part{i}\");"));
        string writes = string.Join("\n", indexes.Select(i => $"Label{i}.Text = part{i}　> 0 ? part{i}.ToString(\"0.00\") : \"\";"));
        using Report report = await LoadAsync();
        string code = report.Document.ScriptCode;
        report.Document.ScriptCode = code[..code.IndexOf("private void ShowTotals", StringComparison.Ordinal)]
            + "private void Group(object sender, EventArgs e) { // 分类展示\n" + reads + "\n" + writes + " } } }";
        ReportBand footer = Assert.Single(report.Document.Pages[0].Bands, band => band.Kind == ReportBandKind.ColumnFooter);
        footer.Components.RemoveAll(component => component.Name != "Whole");
        foreach (int i in indexes)
            footer.Components.Add(new TextObject
            {
                Name = $"Label{i}", Expression = "[Units]",
                ScriptEvents = new[] { "BeforePrint", "AfterData", "AfterPrint" }.Select(name =>
                    new ReportScriptEventBinding { EventName = name, Code = "Group" }).ToList(),
            });
        DataTable table = CreateTable();
        table.Rows.Add("X", 12.25m);
        table.Rows.Add("Y", 24.5m);
        table.Rows.Add("Z", 36.75m);
        var items = await PrepareAsync(report, table);
        Assert.All(indexes, i => Assert.Equal("", Text(items, $"Label{i}")));
        Assert.Equal("合计 73.5", Text(items, "Whole"));
        Assert.Single(items, item => item.Content is TextLayoutContent text && text.Text.Contains("73.5", StringComparison.Ordinal));
    }

    /// <summary>批量生成不同键的订阅者，含中文字段值、注释和相同的局部变量名；每个显示结果只属于它的发送方。</summary>
    [Fact]
    public async Task IndependentSendersCanShareTheSameLookupShape()
    {
        XDocument template = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "display-rules.frx"));
        XElement script = template.Root!.Element("ScriptText")!;
        int first = script.Value.IndexOf("private void ReadFirst", StringComparison.Ordinal);
        int end = script.Value.IndexOf("private void ReadCombined", StringComparison.Ordinal);
        string method = script.Value[first..end];
        var indexes = Enumerable.Range(1, 19);
        script.Value = "using System; using FastReport.Data; namespace FastReport { public class ReportScript {\n"
            + string.Concat(indexes.Select(i => method.Replace("ReadFirst", $"Lookup{i}", StringComparison.Ordinal)
                .Replace("\"East\"", $"\"区域{i}\" /* 按区域查找 */", StringComparison.Ordinal))) + "} }";
        XElement summary = template.Descendants("ReportSummaryBand").Single();
        summary.ReplaceNodes(indexes.Select(i => new XElement("TextObject", new XAttribute("Name", $"Zone{i}"),
            new XAttribute("BeforePrintEvent", $"Lookup{i}"), new XAttribute("Text", "待定"),
            new XAttribute("Width", "70"), new XAttribute("Height", "15"))));
        template.Descendants("ColumnFooterBand").Remove();
        template.Descendants("ReportTitleBand").Remove();
        using Report report = await Report.FromStringAsync(template.ToString(), "zones.frx");
        DataTable table = CreateTable();
        table.Rows.Add(" 区域3 ", 36.75m);
        table.Rows.Add("区域1", 12.25m);
        table.Rows.Add("区域2", 24.5m);
        var items = await PrepareAsync(report, table);
        Assert.Equal("12.25", Text(items, "Zone1"));
        Assert.Equal("24.50", Text(items, "Zone2"));
        Assert.Equal("36.75", Text(items, "Zone3"));
        Assert.All(indexes.Skip(3), i => Assert.Equal("", Text(items, $"Zone{i}")));
    }

    /// <summary>包含受保护的报表级命名事件时，不允许静态显示规则替代宿主授权。</summary>
    /// <param name="start">真为开始事件，假为结束事件。</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LifecycleGateStillRequiresAuthorization(bool start)
    {
        using Report report = await LoadAsync();
        if (start) report.StartReportEvent = "ShowTotals";
        else report.FinishReportEvent = "ShowTotals";
        Assert.Null(NativeDisplayRules.Create(report.Document));
        await Assert.ThrowsAsync<ReportScriptException>(() => report.PrepareAsync());
        Assert.False(report.IsPrepared);
        Assert.False(report.AllowScriptExecution);
    }

    /// <summary>准备取消时中止只读扫描，单个提供器不能从另一数据表复用缓存金额。</summary>
    [Fact]
    public async Task CancellationAndTableIdentityAreRespected()
    {
        using Report report = await LoadAsync();
        using CancellationTokenSource stop = new();
        var read = NativeDisplayRules.Create(report.Document, stop.Token)!;
        var target = Assert.IsType<TextObject>(report.FindObject("First"));
        ReportExecutionContext context = new();
        context.SetTable(new ReportDataTable("Stock", [new(new Dictionary<string, object?> { ["Zone"] = "East", ["Amount"] = 8m })]));
        Assert.Equal(8m.ToString("0.00", CultureInfo.CurrentCulture), read(target, context));
        context.SetTable(new ReportDataTable("Stock", []));
        Assert.Equal("", read(target, context));
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => read(target, context));
        Assert.Throws<OperationCanceledException>(() => NativeDisplayRules.Create(report.Document, stop.Token));
    }

    /// <summary>拒绝绑定冲突、非显示触发器、越界列、取值变化与不存在的目标，不能部分采用同一脚本的其他组。</summary>
    /// <param name="change">合成模板中的独立破坏类型。</param>
    [Theory]
    [InlineData("duplicate")]
    [InlineData("other-handler")]
    [InlineData("click-only")]
    [InlineData("hidden")]
    [InlineData("no-column")]
    [InlineData("disabled")]
    [InlineData("cross-table")]
    [InlineData("wrong-variable")]
    [InlineData("suffix")]
    [InlineData("limit")]
    public async Task AmbiguousOrIncompleteRulesAreIgnoredAsAUnit(string change)
    {
        using Report report = await LoadAsync();
        ReportDocument document = report.Document;
        var counted = Assert.IsType<TextObject>(report.FindObject("Counted"));
        Assert.NotNull(NativeDisplayRules.Create(document));
        switch (change)
        {
            case "duplicate": document.Pages[0].Bands[0].Components.Add(new TextObject { Name = counted.Name }); break;
            case "other-handler": counted.ScriptEvents[1].Code = "AnotherMethod"; break;
            case "click-only": counted.ScriptEvents = [new() { EventName = "Click", Code = "ShowTotals" }]; break;
            case "hidden": counted.IsVisible = false; break;
            case "no-column": document.DataSources[0].Fields.RemoveAll(field => field.Name == "Mode"); break;
            case "disabled": document.DataSources[0].Enabled = false; break;
            case "cross-table": document.ScriptCode = document.ScriptCode.Replace("Stock.Zone", "Other.Zone", StringComparison.Ordinal); break;
            case "wrong-variable": document.ScriptCode = document.ScriptCode.Replace("差异.ToString", "总量.ToString", StringComparison.Ordinal); break;
            case "suffix": document.ScriptCode += "System.Console.WriteLine(1);"; break;
            case "limit": document.ScriptCode = document.ScriptCode.PadRight(65537); break;
        }
        Assert.Null(NativeDisplayRules.Create(document));
    }

    /// <summary>拒绝从不完整或带有其他副作用的代码中截取规则，保留普通模板内容，不创建脚本实例。</summary>
    /// <param name="extra">插入原声明之前的不受支持内容。</param>
    [Theory]
    [InlineData("throw new Exception();")]
    [InlineData("Report.SetParameterValue(\"Unexpected\", true);")]
    [InlineData("if (false) return;")]
    [InlineData("#if NEVER\n#endif\n")]
    [InlineData("/*")]
    public async Task UnsupportedHandlerIsNeverPartiallyApplied(string extra)
    {
        using Report report = await LoadAsync();
        report.Document.ScriptCode = report.Document.ScriptCode.Replace("string expected", extra + "\nstring expected", StringComparison.Ordinal);
        DataTable table = CreateTable();
        table.Rows.Add("East", 5m);
        var items = await PrepareAsync(report, table);
        Assert.Equal("未匹配", Text(items, "First"));
        Assert.Null(report.GetParameterValue("Unexpected"));
        Assert.False(report.AllowScriptExecution);
        Assert.Null(report.InvokeMethod("ReadFirst", []));
    }

    /// <summary>从测试项目随附的独立 FRX 加载，保留默认脚本策略。</summary>
    /// <returns>由调用方释放且未登记数据的报表。</returns>
    private static Task<Report> LoadAsync() =>
        Report.FromFileAsync(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "display-rules.frx"));

    /// <summary>构造与合成字典对应的空表，测试自行添加记录。</summary>
    /// <returns>独立行集合，允许数据库空值。</returns>
    private static DataTable CreateTable()
    {
        DataTable table = new("Stock");
        table.Columns.Add("Zone");
        table.Columns.Add("Amount", typeof(decimal));
        table.Columns.Add("Mode");
        table.Columns.Add("Grade");
        return table;
    }

    /// <summary>按固定区域登记本次输入并获取准备后的单页，离开时恢复原区域。</summary>
    /// <param name="report">当前测试的报表。</param>
    /// <param name="table">本次内存输入。</param>
    /// <returns>包含表格内对象的页面组件。</returns>
    private static async Task<LayoutComponent[]> PrepareAsync(Report report, DataTable table)
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            report.RegisterData(table, table.TableName);
            return Assert.Single((await report.PrepareAsync()).Pages).Bands.SelectMany(band => band.Components).ToArray();
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    /// <summary>按组件名读取唯一准备文本，避免只核对整页是否出现同一数值。</summary>
    /// <param name="items">单页组件。</param>
    /// <param name="name">合成模板中的文本对象名称。</param>
    /// <returns>输出文本，包含明确的空串。</returns>
    private static string Text(LayoutComponent[] items, string name) =>
        Assert.IsType<TextLayoutContent>(Assert.Single(items, item => item.SourceName == name).Content).Text;
}
