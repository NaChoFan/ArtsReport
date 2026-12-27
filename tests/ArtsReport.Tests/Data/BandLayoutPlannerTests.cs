using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Data;

/// <summary>验证每条记录形成的布局块、分组和报表汇总各自保留正确的行范围。</summary>
public sealed class BandLayoutPlannerTests
{
    /// <summary>平铺数据和虚拟行都应保留全量记录，修改模板后重新规划应按新归属添加子带。</summary>
    /// <param name="virtualRows">是否使用未绑定数据源的虚拟行。</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FlatRowsRecheckChildBindingsOnTheNextPass(bool virtualRows)
    {
        ReportBand root = new() { Name = "Rows", DataSourceName = virtualRows ? null : "Items", RowCount = 3 };
        ReportPage page = new() { Bands = [root] };
        ReportExecutionContext context = new();
        context.SetTable(new("Items", [new(), new(), new()]));
        BandLayoutPlanner planner = new();

        var flat = planner.CreatePlans(page, context, []);
        Assert.Equal(new[] { "Rows", "Rows", "Rows" }, flat.Select(plan => plan.Band.Name));
        Assert.NotSame(flat[0].DataRow, flat[1].DataRow);
        page.Bands.Add(new() { Name = "Note", Kind = ReportBandKind.Child, ParentBandName = "rows" });
        var expanded = planner.CreatePlans(page, context, []);
        Assert.Equal(new[] { "Rows", "Note", "Rows", "Note", "Rows", "Note" }, expanded.Select(plan => plan.Band.Name));
        Assert.Same(expanded[0].DataRow, expanded[1].DataRow);
        Assert.Same(expanded[4].DataRow, expanded[5].DataRow);
    }

    /// <summary>忽略大小写关联递归子带和明细，跨行复用临时列表时保留既有分页计划。</summary>
    /// <param name="columns">单栏复用临时列表，多栏保留独立的测量块。</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void NestedPlansKeepTheirRowsAndDepthFirstOrder(int columns)
    {
        ReportBand root = new() { Name = "Orders", DataSourceName = "orders", ColumnCount = columns, KeepDetail = true };
        ReportPage page = new() { Bands = [
            new() { Name = "Title", Kind = ReportBandKind.DataHeader, RepeatOnEveryPage = true },
            root,
            new() { Name = "Lines", ParentBandName = "ORDERS", DataSourceName = "lines",
                ParentKeyExpression = "Id", DetailKeyExpression = "OrderId" },
            new() { Name = "Tax", ParentBandName = "lines", DataSourceName = "tax" },
            new() { Name = "Note", Kind = ReportBandKind.Child, ParentBandName = "orders" },
            new() { Name = "More", Kind = ReportBandKind.Child, ParentBandName = "NOTE" },
            new() { Name = "LineNote", Kind = ReportBandKind.Child, ParentBandName = "Lines" },
            new() { Name = "End", Kind = ReportBandKind.DataFooter },
            new() { Name = "Summary", Kind = ReportBandKind.ReportSummary },
        ] };
        ReportDataRow first = new(), second = new(), firstLine = new(), secondLine = new(), tax = new();
        first.Set("Id", 1);
        second.Set("Id", 2);
        firstLine.Set("OrderId", 1);
        secondLine.Set("OrderId", 2);
        ReportExecutionContext context = new();
        context.SetTable(new("Orders", [first, second]));
        context.SetTable(new("Lines", [secondLine, firstLine]));
        context.SetTable(new("Tax", [tax]));

        var plans = new BandLayoutPlanner().CreatePlans(page, context, []);

        Assert.Equal(new[] { "Title", "Orders", "Note", "More", "Lines", "LineNote", "Tax",
            "Orders", "Note", "More", "Lines", "LineNote", "Tax", "End", "Summary" }, plans.Select(plan => plan.Band.Name));
        Assert.Equal(new[] { first, second }, plans[^2].AggregateRows);
        Assert.Equal(new[] { first, firstLine, tax, second, secondLine, tax }, plans[^1].AggregateRows);
        foreach (int start in new[] { 1, 7 })
        {
            var parent = plans[start];
            Assert.Same(parent.DataRow, plans[start + 2].DataRow);
            Assert.Same(root, plans[start + 2].RowOwnerBand);
            Assert.Same(plans[start + 3].DataRow, plans[start + 4].DataRow);
            Assert.Same(plans[start + 3].Band, plans[start + 4].RowOwnerBand);
            Assert.Same(parent, plans[start + 5].RepeatGroupHeaderContext);
            Assert.Equal(plans.GetRange(start + 1, 5), parent.KeepWithNextPlans);
            if (columns == 1) Assert.Null(parent.ColumnBlockPlans);
            else Assert.Equal(plans.GetRange(start, 6), parent.ColumnBlockPlans);
        }
    }

    /// <summary>首行分组回调变更后续子带归属和数据表时，后续记录应使用新配置，且分组切换独立。</summary>
    [Fact]
    public void GroupLookupCanAttachChildrenAndReplaceDetailTableBetweenRows()
    {
        ReportBand child = new() { Name = "Note", Kind = ReportBandKind.Child, ParentBandName = "Other" };
        ReportBand detail = new() { Name = "Detail", DataSourceName = "Lines", ParentBandName = "Other" };
        ReportPage page = new() { Bands = [
            new() { Name = "Group", Kind = ReportBandKind.GroupHeader, GroupExpression = "[Lookup.Key]" },
            new() { Name = "Root", DataSourceName = "Orders" }, child, detail,
            new() { Name = "End", Kind = ReportBandKind.GroupFooter, GroupHeaderName = "Group" },
        ] };
        ReportDataRow first = new(), second = new(), third = new(), fourth = new(), replacement = new();
        ReportExecutionContext context = new();
        context.SetTable(new("Orders", [first, second, third, fourth]));
        context.SetTable(new("Lines", [new()]));
        context.ResolveRelatedFieldValue = (_, row, _) =>
        {
            if (row == first)
            {
                child.ParentBandName = "root";
                detail.ParentBandName = "ROOT";
                context.SetTable(new("LINES", [replacement]));
            }
            return row == third ? 2 : 1;
        };

        var plans = new BandLayoutPlanner().CreatePlans(page, context, []);

        Assert.Equal(new[] { second, third, fourth }, plans.Where(plan => plan.Band == child).Select(plan => plan.DataRow));
        Assert.Equal(new[] { replacement, replacement, replacement }, plans.Where(plan => plan.Band == detail).Select(plan => plan.DataRow));
        var footers = plans.Where(plan => plan.Band.Kind == ReportBandKind.GroupFooter).ToArray();
        Assert.Equal(new[] { first, second }, footers[0].AggregateRows);
        Assert.Equal(new[] { third }, footers[1].AggregateRows);
        Assert.Equal(new[] { fourth }, footers[2].AggregateRows);
    }

    /// <summary>分组取值错误向上传播，不能泄漏临时行或破坏下次规划。</summary>
    [Fact]
    public void FailedGroupLookupRestoresExecutionContext()
    {
        ReportPage page = new() { Bands = [
            new() { Name = "Group", Kind = ReportBandKind.GroupHeader, GroupExpression = "[Lookup.Key]" },
            new() { Name = "Root", DataSourceName = "Orders" },
        ] };
        ReportDataRow original = new();
        InvalidOperationException failure = new("分组回调异常");
        ReportExecutionContext context = new()
        {
            CurrentRow = original,
            CurrentDataSourceName = "Original",
            ResolveRelatedFieldValue = (_, _, _) => throw failure,
        };
        context.SetTable(new("Orders", [new()]));
        BandLayoutPlanner planner = new();

        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => planner.CreatePlans(page, context, [])));
        Assert.Same(original, context.CurrentRow);
        Assert.Equal("Original", context.CurrentDataSourceName);
        context.ResolveRelatedFieldValue = null;
        Assert.Equal(new[] { "Group", "Root" }, planner.CreatePlans(page, context, []).Select(plan => plan.Band.Name));
    }
}
