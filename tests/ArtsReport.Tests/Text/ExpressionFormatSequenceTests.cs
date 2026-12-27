using System.Reflection;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using Microsoft.AspNetCore.Components;

namespace ArtsReport.Tests.Text;

/// <summary>第一项参与完整格式交换的原子事务、模板往返及回退执行门禁。</summary>
public sealed class ExpressionFormatSequenceTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    /// <summary>真实交换回调只发完整序列，包含第一项；副本、Excel/正文及一次撤销恢复。</summary>
    [Fact]
    public async Task PrimarySwapUsesSingleFullSequenceTransaction()
    {
        DesignerState state = new(); state.AddText(); var text = Assert.IsType<TextObject>(state.SelectedComponent);
        text.Text = "[V]|[V]"; text.FormatString = "0.000"; text.NumberFormat = Number(2);
        var original = new ReportValueFormat { Kind = ReportValueFormatKind.Boolean, TrueText = "是", FalseText = " " };
        text.AdditionalFormats = [new() { ValueFormat = original }]; int additionalCalls = 0;
        var editor = Editor(text, sequence => state.SetTextFormatSequence(text, sequence));
        typeof(ExpressionFormatListEditor).GetProperty("ValueChanged")!.SetValue(editor, EventCallback.Factory.Create<List<ReportExpressionFormat>>(new object(), (List<ReportExpressionFormat> _) => additionalCalls++));
        int before = Snapshots(state); await Swap(editor, 0); Assert.Equal(before + 1, Snapshots(state)); Assert.Equal(0, additionalCalls);
        Assert.Null(text.NumberFormat); Assert.Equal("是", text.ValueFormat!.TrueText); Assert.Equal(" ", text.ValueFormat.FalseText); Assert.Equal(2, text.AdditionalFormats[0].NumberFormat!.DecimalDigits);
        Assert.NotSame(original, text.ValueFormat); Assert.Equal("[V]|[V]", text.Text); Assert.Equal("0.000", text.FormatString);
        original.TrueText = "外部修改"; Assert.Equal("是", text.ValueFormat.TrueText);
        await state.UndoAsync(); text = Assert.IsType<TextObject>(state.SelectedComponent); Assert.Equal(2, text.NumberFormat!.DecimalDigits); Assert.Equal("是", text.AdditionalFormats[0].ValueFormat!.TrueText);
        await state.RedoAsync(); text = Assert.IsType<TextObject>(state.SelectedComponent); Assert.Null(text.NumberFormat); Assert.Equal("是", text.ValueFormat!.TrueText);
    }

    /// <summary>任意后续位置可交换首项，General作为真实位置保存，不循环列表或删除首项。</summary>
    [Fact]
    public async Task ArbitraryPositionAndGeneralSwapKeepSequenceLength()
    {
        TextObject source = new() { NumberFormat = Number(2), AdditionalFormats = [new() { ValueFormat = new() { Kind = ReportValueFormatKind.Date } }, new()] };
        List<ReportExpressionFormat>? changed = null; var editor = Editor(source, sequence => changed = sequence);
        await Swap(editor, 1); Assert.Equal(3, changed!.Count); Assert.Null(changed[0].NumberFormat); Assert.Null(changed[0].ValueFormat); Assert.Equal(ReportValueFormatKind.Date, changed[1].ValueFormat!.Kind); Assert.Equal(2, changed[2].NumberFormat!.DecimalDigits);
        Assert.Equal(2, source.NumberFormat!.DecimalDigits); Assert.Null(source.AdditionalFormats[1].NumberFormat);
    }

    /// <summary>非法首项/后续项及越界在回调/快照前拒绝；没有完整序列父事务不提供交换能力。</summary>
    [Fact]
    public async Task InvalidOrUnwiredSwapCannotSubmit()
    {
        int calls = 0; TextObject source = new() { NumberFormat = new(), ValueFormat = new(), AdditionalFormats = [new()] };
        var editor = Editor(source, _ => calls++); await Swap(editor, 0); Assert.Equal(0, calls);
        source.ValueFormat = null; editor = Editor(source, _ => calls++); await Swap(editor, -1); await Swap(editor, 2); Assert.Equal(0, calls);
        typeof(ExpressionFormatListEditor).GetProperty("SequenceChanged")!.SetValue(editor, default(EventCallback<List<ReportExpressionFormat>>)); await Swap(editor, 0); Assert.Equal(0, calls);
        DesignerState state = new(); state.AddText(); var text = Assert.IsType<TextObject>(state.SelectedComponent); int before = Snapshots(state);
        Assert.Throws<ArgumentException>(() => state.SetTextFormatSequence(text, []));
        Assert.Throws<ArgumentException>(() => state.SetTextFormatSequence(text, [new() { NumberFormat = new(), ValueFormat = new() }])); Assert.Equal(before, Snapshots(state)); Assert.Null(text.NumberFormat);
    }

    /// <summary>完整序列批量替换明确统一不同首项，各格深副本，一次撤销恢复每格原策略且保留Excel/正文。</summary>
    [Fact]
    public async Task BatchSequenceReplacementKeepsCopiesAndUndoRestoresEachFirstFormat()
    {
        DesignerState state = new(); state.AddTable(); var table = Assert.IsType<TableObject>(state.SelectedComponent);
        var first = table.Rows[0].Cells[0]; var second = table.Rows[0].Cells[1]; first.Text = "A"; second.Text = "B"; first.FormatString = "0.000"; second.FormatString = "0.0";
        first.NumberFormat = Number(2); second.ValueFormat = new() { Kind = ReportValueFormatKind.Boolean };
        state.SelectTableCell(table, first); state.SelectTableCell(table, second, true); int before = Snapshots(state);
        state.SetSelectedTableCellFormatSequence([new() { ValueFormat = new() { Kind = ReportValueFormatKind.Boolean, TrueText = "是" } }, new() { NumberFormat = Number(2) }]);
        Assert.Equal(before + 1, Snapshots(state)); Assert.Null(first.NumberFormat); Assert.Null(second.NumberFormat); Assert.NotSame(first.ValueFormat, second.ValueFormat); Assert.NotSame(first.AdditionalFormats[0].NumberFormat, second.AdditionalFormats[0].NumberFormat);
        first.ValueFormat!.TrueText = "修改"; Assert.Equal("是", second.ValueFormat!.TrueText); Assert.Equal("A", first.Text); Assert.Equal("B", second.Text); Assert.Equal("0.000", first.FormatString); Assert.Equal("0.0", second.FormatString);
        await state.UndoAsync(); table = Assert.IsType<TableObject>(state.SelectedComponent); Assert.Equal(2, table.Rows[0].Cells[0].NumberFormat!.DecimalDigits); Assert.Equal(ReportValueFormatKind.Boolean, table.Rows[0].Cells[1].ValueFormat!.Kind); Assert.Empty(table.Rows[0].Cells[1].AdditionalFormats);
    }

    /// <summary>交换后新的第一项也是超范围回退格式，三格式保存重开不恢复旧首项或改变求值次数。</summary>
    [Theory]
    [InlineData(TemplateFormat.Json)] [InlineData(TemplateFormat.Xml)] [InlineData(TemplateFormat.Frx)]
    public async Task SwappedFirstDeterminesFallbackAfterTemplateRoundTrip(TemplateFormat format)
    {
        DesignerState state = new(); state.AddText(); var text = Assert.IsType<TextObject>(state.SelectedComponent);
        text.Text = "[V]|[V]|[V]"; text.NumberFormat = Number(2); text.AdditionalFormats = [new() { NumberFormat = Number(0) }];
        var editor = Editor(text, sequence => state.SetTextFormatSequence(text, sequence)); await Swap(editor, 0);
        var report = new ReportDocument { Pages = [new() { Bands = [new() { Height = 10, Components = [text] }] }] };
        IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0; report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        int calls = 0; var component = new ReportComponentLayoutFactory().Create(report.Pages[0].Bands[0].Components[0], 0, new() { EvaluateExpression = (_, _) => { calls++; return 1.25m; } });
        Assert.Equal("1|1.25|1", Assert.IsType<TextLayoutContent>(component.Content).Text); Assert.Equal(3, calls);
    }

    private static ReportNumberFormat Number(int decimals) => new() { UseLocale = false, DecimalDigits = decimals, DecimalSeparator = ".", GroupSeparator = "," };
    private static ExpressionFormatListEditor Editor(TextObject source, Action<List<ReportExpressionFormat>> callback)
    {
        var editor = new ExpressionFormatListEditor();
        typeof(ExpressionFormatListEditor).GetProperty("Value")!.SetValue(editor, source.AdditionalFormats);
        typeof(ExpressionFormatListEditor).GetProperty("PrimaryNumberFormat")!.SetValue(editor, source.NumberFormat);
        typeof(ExpressionFormatListEditor).GetProperty("PrimaryValueFormat")!.SetValue(editor, source.ValueFormat);
        typeof(ExpressionFormatListEditor).GetProperty("SequenceChanged")!.SetValue(editor, EventCallback.Factory.Create<List<ReportExpressionFormat>>(new object(), callback)); return editor;
    }
    private static Task Swap(ExpressionFormatListEditor editor, int index) => (Task)typeof(ExpressionFormatListEditor).GetMethod("SwapPrimaryAsync", Private)!.Invoke(editor, [index])!;
    private static int Snapshots(DesignerState state)
    {
        var stack = typeof(DesignerState).GetField("_undoSnapshots", Private)!.GetValue(state)!; return (int)stack.GetType().GetProperty("Count")!.GetValue(stack)!;
    }
}
