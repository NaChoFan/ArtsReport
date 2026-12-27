using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Integration;

/// <summary>真实Prepare普通表格源格和容器内定位，不使用分页克隆或临时Text名称猜位置。</summary>
public sealed class PreparationTableDiagnosticTests
{
    /// <summary>表头/正文、直接表达式/内嵌正文与容器嵌套都定位到物理源格，细通知不被粗通知覆盖。</summary>
    [Theory]
    [InlineData(false, false, false)][InlineData(true, false, false)]
    [InlineData(false, true, false)][InlineData(true, true, false)]
    [InlineData(false, false, true)][InlineData(true, false, true)]
    public async Task ActualSourceCellIsIdentified(bool header, bool explicitExpression, bool nested)
    {
        using Report report = await Report.FromStringAsync("{\"pages\":[{\"bands\":[{\"kind\":\"ReportTitle\",\"height\":30}]}]}");
        int row = header ? 0 : 1;
        TableCell bad = new() { Text = explicitExpression ? "不参与求值" : "好[1+1]错[1 + * 2]", Expression = explicitExpression ? "1 + * 2" : null };
        TableObject table = new() { Name = "BadTable", Width = 70, Height = 16, HeaderRowCount = 1, Columns = [new() { Width = 35 }, new() { Width = 35 }],
            Rows = [new() { Height = 8, Cells = [new() { Text = "标题" }, header ? bad : new() { Text = "正常" }] },
                new() { Height = 8, Cells = [new() { Text = "值" }, header ? new() { Text = "正常" } : bad] }] };
        report.Document.Pages[0].Bands[0].Components.Add(nested
            ? new ContainerObject { Name = "Box", Width = 80, Height = 20, Components = [table] } : table);
        await Assert.ThrowsAsync<ReportExpressionException>(() => report.PrepareAsync());
        var diagnostic = Assert.IsType<ReportPreparationDiagnostic>(report.LastPreparationDiagnostic);
        Assert.Equal("BadTable", diagnostic.ComponentName); Assert.Equal(nameof(TableObject), diagnostic.ComponentType);
        Assert.Equal("/Pages/0/Bands/0/Components/0" + (nested ? "/Components/0" : ""), diagnostic.Path);
        Assert.Equal($"Rows/{row}/Cells/1" + (explicitExpression ? "" : "/Text"), diagnostic.Property);
        if (explicitExpression) { Assert.Null(diagnostic.FragmentOrdinal); Assert.Null(diagnostic.Character); }
        else { Assert.Equal(1, diagnostic.FragmentOrdinal); Assert.Equal(bad.Text.IndexOf("[1 + * 2]", StringComparison.Ordinal), diagnostic.Character); }
    }

    /// <summary>内层Text失败定位真实子组件，不落到外层Box或同名替身。</summary>
    [Fact]
    public async Task NestedTextDoesNotPointAtOuterContainer()
    {
        using Report report = await Report.FromStringAsync("{\"pages\":[{\"bands\":[{\"kind\":\"ReportTitle\",\"height\":30}]}]}");
        TextObject bad = new() { Name = "Same", Text = "说明 [1 + * 2]", Width = 50, Height = 6 };
        ContainerObject inner = new() { Name = "Inner", Width = 60, Height = 15,
            Components = [new TextObject { Name = "Same", Text = "正常", Width = 50, Height = 6 }, bad] };
        report.Document.Pages[0].Bands[0].Components.Add(new ContainerObject { Name = "Outer", Width = 70, Height = 20, Components = [inner] });
        await Assert.ThrowsAsync<ReportExpressionException>(() => report.PrepareAsync());
        var diagnostic = Assert.IsType<ReportPreparationDiagnostic>(report.LastPreparationDiagnostic);
        Assert.Equal(nameof(TextObject), diagnostic.ComponentType); Assert.Equal("Same", diagnostic.ComponentName);
        Assert.Equal("/Pages/0/Bands/0/Components/0/Components/0/Components/1", diagnostic.Path); Assert.Equal("Text", diagnostic.Property);
        Assert.Equal(3, diagnostic.Character);
    }

    /// <summary>组件查找仍保持页面/带/组件先序及引用去重，不因复用带路径遍历而遇循环死转。</summary>
    [Fact]
    public async Task ExistingFindObjectOrderingAndCyclesRemainSafe()
    {
        using Report report = await Report.FromStringAsync("{\"pages\":[{\"name\":\"Target\",\"bands\":[{\"kind\":\"ReportTitle\",\"height\":30}]}]}");
        ContainerObject box = new() { Name = "Target", Width = 60, Height = 20 };
        TextObject child = new() { Name = "Target", Text = "合成", Width = 50, Height = 6 }; box.Components.Add(child);
        report.Document.Pages[0].Bands[0].Components.Add(box);
        Assert.Same(report.Document.Pages[0], report.FindObject("Target")); report.Document.Pages[0].Name = "Page";
        Assert.Same(box, report.FindObject("Target")); box.Name = "Box"; Assert.Same(child, report.FindObject("Target"));
        box.Components.Insert(0, box); Assert.Null(report.FindObject("Missing")); Assert.Same(child, report.FindObject("Target"));
    }

    /// <summary>前格合并两列后，失败格视觉列为第三列，但诊断仍指向源Rows/Cells中的第二个条目。</summary>
    [Fact]
    public async Task ColumnSpanDoesNotReplaceSourceCellIndex()
    {
        using Report report = await Report.FromStringAsync("{\"pages\":[{\"bands\":[{\"kind\":\"ReportTitle\",\"height\":30}]}]}");
        report.Document.Pages[0].Bands[0].Components.Add(new TableObject { Name = "MergedTable", Width = 60, Height = 8,
            Columns = [new() { Width = 20 }, new() { Width = 20 }, new() { Width = 20 }],
            Rows = [new() { Height = 8, Cells = [new() { Text = "合并", ColumnSpan = 2 }, new() { Text = "错 [1 + * 2]" }] }] });
        await Assert.ThrowsAsync<ReportExpressionException>(() => report.PrepareAsync());
        var diagnostic = Assert.IsType<ReportPreparationDiagnostic>(report.LastPreparationDiagnostic);
        Assert.Equal("Rows/0/Cells/1/Text", diagnostic.Property); Assert.Equal(2, diagnostic.Character);
    }

    /// <summary>条件结果非bool仍抛原布局异常，位置只取原条件观察器给出的实际源格和物理规则序号。</summary>
    [Fact]
    public async Task ConditionTypeFailureKeepsItsRuleIndex()
    {
        using Report report = await Report.FromStringAsync("{\"pages\":[{\"bands\":[{\"kind\":\"ReportTitle\",\"height\":30}]}]}");
        report.Document.Pages[0].Bands[0].Components.Add(new TableObject { Name = "ConditionalTable", Width = 60, Height = 8,
            Columns = [new() { Width = 60 }], Rows = [new() { Height = 8, Cells = [new() { Text = "正常",
                ConditionalFormats = [new(), new() { Condition = "1" }] }] }] });
        await Assert.ThrowsAsync<ReportLayoutException>(() => report.PrepareAsync());
        var diagnostic = Assert.IsType<ReportPreparationDiagnostic>(report.LastPreparationDiagnostic);
        Assert.Equal("Rows/0/Cells/0/ConditionalFormats/1/Condition", diagnostic.Property);
        Assert.Null(diagnostic.FragmentOrdinal); Assert.Null(diagnostic.Character);
    }
}
