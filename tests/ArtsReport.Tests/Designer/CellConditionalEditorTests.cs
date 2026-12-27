using System.Reflection;
using System.Net;
using ArtsReport.Core;
using ArtsReport.Designer.Abstractions;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArtsReport.Tests.Designer;

/// <summary>条件样式编辑、顺序、角色限制、统一校验及真实回调事务门禁。</summary>
public sealed class CellConditionalEditorTests
{
    private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;

    /// <summary>组件模式允许可见性三态，副本不覆盖字体边框和原条件；默认单元格模式仍拒绝隐藏。</summary>
    [Theory]
    [InlineData("False", false)] [InlineData("True", true)] [InlineData("", null)]
    public async Task ComponentVisibilityUsesExplicitThreeStates(string value, bool? expected)
    {
        List<ReportConditionalFormat> original = [new() { Condition = "true", Visible = true, FontFamily = "Calibri", BorderLines = ReportBorderLines.All }];
        List<List<ReportConditionalFormat>> changes = [];
        var editor = Editor(original, changes.Add);
        typeof(CellConditionalFormatEditor).GetProperty("AllowHidden")!.SetValue(editor, true);
        await Commit(editor, nameof(ReportConditionalFormat.Visible), value);
        var changed = Assert.Single(changes)[0]; Assert.Equal(expected, changed.Visible); Assert.True(original[0].Visible);
        Assert.Equal("Calibri", changed.FontFamily); Assert.Equal(ReportBorderLines.All, changed.BorderLines);
        Assert.NotSame(original[0], changed);
    }

    /// <summary>完整组件条件替换只影响目标对象，错误校验在快照前发生，一次撤销保留原列表及其他属性。</summary>
    [Fact]
    public async Task ComponentConditionCommandValidatesBeforeSnapshotAndSupportsUndo()
    {
        DesignerState state = new(); state.AddText(); var text = Assert.IsType<TextObject>(state.SelectedComponent);
        text.Text = "Original"; text.FontFamily = "OriginalFont"; text.ConditionalFormats = [new() { Condition = "original", Bold = true }];
        List<ReportConditionalFormat> rules = [new() { Condition = "true", Visible = false, FontFamily = "Calibri", BorderWidth = 2 }];
        state.SetComponentConditions(text, rules);
        Assert.NotSame(rules[0], text.ConditionalFormats[0]); Assert.False(text.ConditionalFormats[0].Visible);
        Assert.Throws<ArgumentException>(() => state.SetComponentConditions(text, [new() { FontSize = double.NaN }]));
        await state.UndoAsync(); text = Assert.IsType<TextObject>(state.SelectedComponent);
        Assert.Equal("original", Assert.Single(text.ConditionalFormats).Condition); Assert.True(text.ConditionalFormats[0].Bold);
        Assert.Equal("Original", text.Text); Assert.Equal("OriginalFont", text.FontFamily);
        await state.RedoAsync(); text = Assert.IsType<TextObject>(state.SelectedComponent); Assert.False(text.ConditionalFormats[0].Visible);
        state.SetComponentConditions(text, []); Assert.Empty(text.ConditionalFormats);
        await state.UndoAsync(); text = Assert.IsType<TextObject>(state.SelectedComponent); Assert.Equal("Calibri", Assert.Single(text.ConditionalFormats).FontFamily);
    }

    /// <summary>生产编辑器回调进入状态命令，排序是独立一次事务，保持两条规则的内容。</summary>
    [Fact]
    public async Task ComponentEditorCallbackAndOrderUseRealStateTransaction()
    {
        DesignerState state = new(); state.AddText(); var text = Assert.IsType<TextObject>(state.SelectedComponent);
        text.ConditionalFormats = [new() { Condition = "first", Background = "#112233" }, new() { Condition = "second", Visible = false }];
        var editor = Editor(text.ConditionalFormats, rules => state.SetComponentConditions(text, rules));
        typeof(CellConditionalFormatEditor).GetProperty("AllowHidden")!.SetValue(editor, true);
        await Invoke(editor, "MoveAsync", 1, -1);
        Assert.Equal("second", text.ConditionalFormats[0].Condition); Assert.False(text.ConditionalFormats[0].Visible);
        Assert.Equal("#112233", text.ConditionalFormats[1].Background);
        await state.UndoAsync(); text = Assert.IsType<TextObject>(state.SelectedComponent); Assert.Equal("first", text.ConditionalFormats[0].Condition);
        await state.RedoAsync(); text = Assert.IsType<TextObject>(state.SelectedComponent); Assert.Equal("second", text.ConditionalFormats[0].Condition);
    }

    /// <summary>真实渲染组件模式可見性入口，单元格模式不会出现可配置隐藏下拉框。</summary>
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task RenderedEditorSeparatesObjectVisibilityFromCellVisibility(bool allowHidden)
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<CellConditionalFormatEditor>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                ["Value"] = new List<ReportConditionalFormat> { new() { Condition = "true", Visible = false } },
                ["AllowHidden"] = allowHidden, ["Label"] = allowHidden ? "组件条件样式" : "单元格条件样式",
            }));
            string html = WebUtility.HtmlDecode(root.ToHtmlString());
            if (allowHidden) { Assert.Contains("对象可见性", html); Assert.Contains("组件条件样式", html); Assert.Contains("1 条", html); Assert.DoesNotContain("导入的隐藏覆盖尚未支持", html); }
            else { Assert.DoesNotContain("<label>对象可见性", html); Assert.Contains("导入的隐藏覆盖尚未支持", html); }
        });
    }

    /// <summary>非法条件参数在求值前拒绝，普通Table静态诊断保留单元格与规则序号。</summary>
    [Theory]
    [InlineData("size")] [InlineData("width")] [InlineData("color")] [InlineData("lines")] [InlineData("hidden")]
    public void RuntimeAndStaticValidationShareTheSameRule(string feature)
    {
        ReportConditionalFormat format = new() { Condition = "false" };
        switch (feature)
        {
            case "size": format.FontSize = double.PositiveInfinity; break;
            case "width": format.BorderWidth = -1; break;
            case "color": format.BorderColor = "bad"; break;
            case "lines": format.BorderLines = (ReportBorderLines)128; break;
            case "hidden": format.Visible = false; break;
        }
        TableObject table = new() { Name = "BadConditions", Rows = [new() { Cells = [new() { ConditionalFormats = [format] }] }] };
        int calls = 0;
        var error = Assert.Throws<ReportLayoutException>(() => new ReportComponentLayoutFactory().Create(table, 0, new()
        {
            EvaluateExpression = (_, _) => { calls++; return false; }
        }));
        Assert.Equal(format.GetValidationError(false), error.Message); Assert.Equal(0, calls);
        DesignerState state = new(); state.Report.Pages[0].Bands[0].Components.Add(table);
        Assert.Contains(new ReportTemplateValidator().Validate(state.Report), issue => issue.Code == "CELL_HIGHLIGHT_INVALID"
            && issue.ObjectId == table.Id && issue.Path.EndsWith("单元格[0,0]/条件[0]", StringComparison.Ordinal));
    }

    /// <summary>非法字段不触发父级提交，保留原模型。</summary>
    [Theory]
    [InlineData(nameof(ReportConditionalFormat.FontSize), "0")]
    [InlineData(nameof(ReportConditionalFormat.FontSize), "NaN")]
    [InlineData(nameof(ReportConditionalFormat.BorderWidth), "-1")]
    [InlineData(nameof(ReportConditionalFormat.BorderWidth), "Infinity")]
    [InlineData(nameof(ReportConditionalFormat.Foreground), "red")]
    [InlineData(nameof(ReportConditionalFormat.Background), "#zzzzzz")]
    [InlineData(nameof(ReportConditionalFormat.Bold), "bad")]
    [InlineData(nameof(ReportConditionalFormat.BorderLines), "128")]
    [InlineData(nameof(ReportConditionalFormat.Visible), "False")]
    public async Task InvalidInputsDoNotCommit(string field, string value)
    {
        List<ReportConditionalFormat> original = [new() { Condition = "true", Background = "#123456" }];
        List<List<ReportConditionalFormat>> changes = [];
        var editor = Editor(original, changes.Add);
        await Commit(editor, field, value);
        Assert.Empty(changes); Assert.Equal("#123456", original[0].Background); Assert.Null(original[0].FontSize);
        Assert.NotNull(typeof(CellConditionalFormatEditor).GetField("_error", PrivateInstance)!.GetValue(editor));
    }

    /// <summary>三态覆盖及移动、添加、清除使用独立规则副本；禁用角色不接受修改。</summary>
    [Fact]
    public async Task RuleOrderAndNullableOverridesArePreserved()
    {
        List<ReportConditionalFormat> original = [new() { Condition = "first", Bold = true }, new() { Condition = "second" }];
        List<List<ReportConditionalFormat>> changes = [];
        var editor = Editor(original, changes.Add);
        await Commit(editor, nameof(ReportConditionalFormat.Bold), "False");
        Assert.False(changes[^1][0].Bold); Assert.True(original[0].Bold); Assert.NotSame(original[0], changes[^1][0]);
        await Commit(editor, nameof(ReportConditionalFormat.Bold), ""); Assert.Null(changes[^1][0].Bold);
        await Invoke(editor, "MoveAsync", 0, 1); Assert.Equal("second", changes[^1][0].Condition);
        await Invoke(editor, "AddAsync"); Assert.Equal(3, changes[^1].Count); Assert.Equal("", changes[^1][2].Condition);
        typeof(CellConditionalFormatEditor).GetProperty("Enabled")!.SetValue(editor, false);
        int count = changes.Count; await Commit(editor, nameof(ReportConditionalFormat.Condition), "changed"); await Invoke(editor, "AddAsync");
        Assert.Equal(count, changes.Count);
        await Invoke(editor, "ClearAsync"); Assert.Empty(changes[^1]); Assert.Equal(2, original.Count);
    }

    /// <summary>批量替换不共享规则，保持内容和格式；无效参数不捕获快照。</summary>
    [Fact]
    public async Task TableRangeConditionsUseSingleUndoAndIndependentCopies()
    {
        DesignerState state = new(); state.AddTable();
        var table = Assert.IsType<TableObject>(state.SelectedComponent);
        var first = table.Rows[0].Cells[0]; var second = table.Rows[0].Cells[1];
        first.Text = "Original"; first.FormatString = "0.00";
        state.SelectTableCell(table, first); state.SelectTableCell(table, second, true);
        List<ReportConditionalFormat> formats = [new() { Condition = "true", Background = "#abcdef", Bold = false }];
        state.SetSelectedTableCellConditions(formats);
        Assert.NotSame(formats[0], first.ConditionalFormats[0]); Assert.NotSame(first.ConditionalFormats[0], second.ConditionalFormats[0]);
        Assert.False(second.ConditionalFormats[0].Bold);
        await state.UndoAsync(); table = Assert.IsType<TableObject>(state.SelectedComponent);
        Assert.Empty(table.Rows[0].Cells[0].ConditionalFormats); Assert.Empty(table.Rows[0].Cells[1].ConditionalFormats);
        await state.RedoAsync(); table = Assert.IsType<TableObject>(state.SelectedComponent);
        Assert.Equal("#abcdef", table.Rows[0].Cells[1].ConditionalFormats[0].Background);
        Assert.Equal("Original", table.Rows[0].Cells[0].Text); Assert.Equal("0.00", table.Rows[0].Cells[0].FormatString);
        Assert.Throws<ArgumentException>(() => state.SetSelectedTableCellConditions([new() { Visible = false }]));
    }

    /// <summary>真实子组件提交经过单元格副本及属性事务，保留数字格式、跨度和原型文字，支持撤销重做。</summary>
    [Fact]
    public async Task MatrixProductionCallbacksPreserveOtherStylesAndUndo()
    {
        DesignerState state = new(); state.AddMatrix(); var matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        TableCell original = new() { Text = "prototype", ColumnSpan = 2, Background = "#112233", FormatString = "0.00", NumberFormat = new() { DecimalDigits = 3 }, ConditionalFormats = [new() { Condition = "true" }] };
        matrix.Appearance = new() { Detail = new() { Height = 9, Detail = original } };
        PropertyInspector inspector = new();
        typeof(PropertyInspector).GetProperty("State", PrivateInstance | BindingFlags.Public)!.SetValue(inspector, state);
        MatrixCellAppearanceEditor parent = new(); typeof(MatrixCellAppearanceEditor).GetProperty("Cell")!.SetValue(parent, original);
        typeof(MatrixCellAppearanceEditor).GetProperty("CellChanged")!.SetValue(parent, EventCallback.Factory.Create<TableCell>(new object(), (TableCell value) =>
            typeof(PropertyInspector).GetMethod("UpdateValue", PrivateInstance)!.Invoke(inspector, [(Action)(() => matrix.Appearance.Detail.Detail = value)])));
        var editor = Editor(original.ConditionalFormats, _ => { });
        typeof(CellConditionalFormatEditor).GetProperty("ValueChanged")!.SetValue(editor, EventCallback.Factory.Create<List<ReportConditionalFormat>>(new object(), (List<ReportConditionalFormat> values) =>
            (Task)typeof(MatrixCellAppearanceEditor).GetMethod("CommitConditionsAsync", PrivateInstance)!.Invoke(parent, [values])!));
        await Commit(editor, nameof(ReportConditionalFormat.Italic), "False");
        var changed = matrix.Appearance.Detail.Detail; Assert.False(changed.ConditionalFormats[0].Italic); Assert.Null(original.ConditionalFormats[0].Italic);
        Assert.Equal("prototype", changed.Text); Assert.Equal(2, changed.ColumnSpan); Assert.Equal("#112233", changed.Background); Assert.Equal("0.00", changed.FormatString);
        Assert.Equal(3, changed.NumberFormat!.DecimalDigits); Assert.NotSame(original.NumberFormat, changed.NumberFormat);
        await state.UndoAsync(); matrix = Assert.IsType<MatrixObject>(state.SelectedComponent); Assert.Null(matrix.Appearance!.Detail.Detail.ConditionalFormats[0].Italic);
        await state.RedoAsync(); matrix = Assert.IsType<MatrixObject>(state.SelectedComponent); Assert.False(matrix.Appearance!.Detail.Detail.ConditionalFormats[0].Italic); Assert.Equal(9, matrix.Appearance.Detail.Height);
    }

    /// <summary>静态校验定位不能执行的角色及样式参数，不求值或修改原模板。</summary>
    [Fact]
    public void StaticValidationLocatesUnsupportedRolesAndInvalidStyles()
    {
        DesignerState state = new(); state.AddMatrix(); var matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        matrix.Appearance = new()
        {
            Headers = [new() { Detail = new() { ConditionalFormats = [new() { Condition = "never-execute" }] } }],
            Detail = new() { RowHeaders = [new() { ConditionalFormats = [new() { Condition = "true" }] }], Detail = new() { ConditionalFormats = [new() { FontSize = double.NaN }, new() { Visible = false }] } }
        };
        var issues = new ReportTemplateValidator().Validate(state.Report);
        Assert.Equal(2, issues.Count(issue => issue.Code == "MATRIX_HIGHLIGHT_CONTEXT_UNSUPPORTED"));
        Assert.Equal(2, issues.Count(issue => issue.Code == "CELL_HIGHLIGHT_INVALID"));
        Assert.Contains(issues, issue => issue.Code == "CELL_HIGHLIGHT_INVALID" && issue.ObjectId == matrix.Id && issue.Path.Contains("明细列/条件[0]", StringComparison.Ordinal));
        Assert.True(double.IsNaN(matrix.Appearance.Detail.Detail.ConditionalFormats[0].FontSize!.Value));
    }

    /// <summary>真实HtmlRenderer检查有序规则、变量提示与三态输入，不作为浏览器视觉验收。</summary>
    [Fact]
    public async Task RealEditorRendersRulesHintsAndUnsupportedContext()
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<CellConditionalFormatEditor>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                ["Value"] = new List<ReportConditionalFormat> { new() { Condition = "M.RowIndex % 2 != 0", Bold = false, Background = "#abcdef" } },
                ["Hint"] = "M.AggregateValue 是产品扩展", ["Enabled"] = false,
            }));
            string html = WebUtility.HtmlDecode(root.ToHtmlString());
            Assert.Contains("条件样式", html); Assert.Contains("1 条", html); Assert.Contains("M.RowIndex % 2 != 0", html); Assert.Contains("产品扩展", html);
            Assert.Contains("暂不支持编辑", html); Assert.Contains("清空全部", html); Assert.Contains("上移", html);
            Assert.Contains("value=\"False\"", html); Assert.Contains("disabled", html);
        });
    }

    /// <summary>设置生产组件参数，不直接改写父模型。</summary>
    private static CellConditionalFormatEditor Editor(List<ReportConditionalFormat> value, Action<List<ReportConditionalFormat>> callback)
    {
        CellConditionalFormatEditor editor = new(); typeof(CellConditionalFormatEditor).GetProperty("Value")!.SetValue(editor, value);
        typeof(CellConditionalFormatEditor).GetProperty("ValueChanged")!.SetValue(editor, EventCallback.Factory.Create(new object(), callback));
        return editor;
    }
    /// <summary>调用真实字段提交入口。</summary>
    private static Task Commit(CellConditionalFormatEditor editor, string field, string value) => Invoke(editor, "CommitAsync", 0, field, new ChangeEventArgs { Value = value });
    /// <summary>复用反射调用生产私有事件处理程序。</summary>
    private static Task Invoke(object editor, string name, params object[] args) => (Task)editor.GetType().GetMethod(name, PrivateInstance)!.Invoke(editor, args)!;
}
