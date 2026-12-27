using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer;

/// <summary>字段插入必须保留数据源身份，不能把同名字段悄悄读成另一张表的值。</summary>
public sealed class DesignerDataBindingWorkflowTests
{
    /// <summary>来源与字段必须属于当前文档的同一个定义，不凭同名或伪造参数接受字段。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RejectsForeignFieldOrBandBeforeAnyMutation(bool foreignBand)
    {
        var (state, band, source, field) = Create();
        if (foreignBand)
        {
            ReportBand external = new() { Kind = ReportBandKind.Data };
            state.BeginDataFieldDrag(source, field);
            state.DropDataField(external, 5, 5);
            Assert.Empty(external.Components);
        }
        else state.AddDataFieldText(source, new() { Name = field.Name });
        Assert.Empty(band.Components);
        Assert.Null(band.DataSourceName);
        Assert.NotNull(state.ErrorMessage);
    }

    private static (DesignerState State, ReportBand Band, ReportDataSource Source, ReportDataField Field) Create()
    {
        DesignerState state = new();
        state.Report.DataSources.Clear();
        ReportDataField field = new() { Name = "Amount", DataType = "Decimal" };
        ReportDataSource source = new() { Name = "Orders", Kind = ReportDataSourceKind.Json, Source = "[{\"Amount\":12.5}]", Fields = [field] };
        state.Report.DataSources.Add(source);
        ReportBand band = state.Report.Pages[0].Bands.Single(item => item.Kind == ReportBandKind.Data);
        band.DataSourceName = null;
        band.Components.Clear();
        state.SelectBand(band);
        return (state, band, source, field);
    }

    /// <summary>单击与拖入都在同一撤销步骤绑定空数据带；撤销同时恢复组件与绑定。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InsertionBindsEmptyBandAndUndoRestoresBoth(bool drag)
    {
        var (state, band, source, field) = Create();
        if (drag) { state.BeginDataFieldDrag(source, field); state.DropDataField(band, 5, 5); }
        else state.AddDataFieldText(source, field);
        Assert.Equal("Orders", band.DataSourceName);
        Assert.Equal("[Orders.Amount]", Assert.IsType<TextObject>(Assert.Single(band.Components)).Expression);
        await state.UndoAsync();
        var restored = state.Report.Pages[0].Bands.Single(item => item.Kind == ReportBandKind.Data);
        Assert.Null(restored.DataSourceName);
        Assert.Empty(restored.Components);
    }

    /// <summary>跨表同名字段要保留显式表名，不能改变原行源、原字段或原组件尺寸。撤销仅移除新字段。</summary>
    /// <param name="draw">为真时通过拖绘放置，否则单击字段。</param>
    /// <returns>完成跨源放置及撤销验证的任务。</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OtherSourceIsQualifiedWithoutChangingCurrentRowOrExistingObject(bool draw)
    {
        var (state, band, source, field) = Create();
        state.AddDataFieldText(source, field);
        var existing = Assert.IsType<TextObject>(state.SelectedComponent);
        var before = (existing.Left, existing.Top, existing.Width, existing.Height);
        ReportDataSource other = new() { Name = "Other", Alias = "另一张表", Fields = [new() { Name = "Amount" }] };
        state.Report.DataSources.Add(other);
        if (draw) { state.BeginDataFieldDrag(other, other.Fields[0]); state.DrawPaletteItem(band, 1, 1, 100, 30); }
        else state.AddDataFieldText(other, other.Fields[0]);
        Assert.Equal(2, band.Components.Count);
        Assert.Same(existing, band.Components[0]);
        Assert.Equal("[Orders.Amount]", existing.Expression);
        Assert.Equal("[Other.Amount]", Assert.IsType<TextObject>(band.Components[1]).Expression);
        Assert.Equal(before, (existing.Left, existing.Top, existing.Width, existing.Height));
        Assert.Equal("Orders", band.DataSourceName);
        Assert.Null(state.ErrorMessage);
        Assert.False(state.HasPendingPaletteItem);
        await state.UndoAsync();
        Assert.Equal("Orders", state.SelectedBand!.DataSourceName);
        Assert.Equal("[Orders.Amount]", Assert.IsType<TextObject>(Assert.Single(state.SelectedBand.Components)).Expression);
    }

    /// <summary>非数据带保留内部表名和同名叶字段的完整路径，即使带上设置过同名架构提示也不简写。</summary>
    [Fact]
    public void HeaderTablePreservesSourceAndNestedFieldPath()
    {
        var (state, _, source, _) = Create();
        var header = state.Report.Pages[0].Bands.Single(item => item.Kind == ReportBandKind.PageHeader);
        header.DataSourceName = source.Name;
        source.Fields = [new() { Name = "City", Path = "Patient.City" }, new() { Name = "City", Path = "Hospital.City" }];
        state.SelectBand(header);
        state.AddDataFieldsLayout(source.Fields.Select(field => (source, field)), DesignerDataFieldLayoutKind.Table);
        var cells = Assert.IsType<TableObject>(Assert.Single(header.Components)).Rows[1].Cells;
        Assert.Equal(["[Orders.Patient.City]", "[Orders.Hospital.City]"], cells.Select(cell => cell.Expression));
    }

    /// <summary>已绑定数据带可以同时放入两张表的字段，保留行源和先后顺序。</summary>
    /// <param name="layout">列表和表格都必须保留每个字段的来源。</param>
    [Theory]
    [InlineData(DesignerDataFieldLayoutKind.FieldList)]
    [InlineData(DesignerDataFieldLayoutKind.Table)]
    public void MixedFieldsAlwaysUseTheirOwnSourceNames(DesignerDataFieldLayoutKind layout)
    {
        var (state, band, source, field) = Create();
        var other = new ReportDataSource { Name = "Info", Fields = [new() { Name = "Amount" }] };
        state.Report.DataSources.Add(other);
        state.BindDataSourceToBand(source, band);
        state.AddDataFieldsLayout([(other, other.Fields[0]), (source, field)], layout);
        Assert.Equal("Orders", band.DataSourceName);
        var expressions = layout == DesignerDataFieldLayoutKind.Table
            ? Assert.IsType<TableObject>(Assert.Single(band.Components)).Rows[1].Cells.Select(cell => cell.Expression)
            : band.Components.Cast<TextObject>().Select(text => text.Expression);
        Assert.Equal(["[Info.Amount]", "[Orders.Amount]"], expressions);
    }

    /// <summary>跨表引用若与表达式保留名或分隔符冲突，应在放置前拒绝，避免读错表。</summary>
    /// <param name="name">不能作为显式表名前缀的内部名称。</param>
    [Theory]
    [InlineData("Fields")]
    [InlineData("parameters")]
    [InlineData("TOTALS")]
    [InlineData("Fields.Table")]
    [InlineData("Other[Table]")]
    public void InvalidQualifiedSourceDoesNotInsertOrResize(string name)
    {
        var (state, band, source, field) = Create();
        state.AddDataFieldText(source, field);
        var existing = Assert.IsType<TextObject>(state.SelectedComponent);
        var before = (existing.Width, existing.Height);
        var other = new ReportDataSource { Name = name, Fields = [new() { Name = "Amount" }] };
        state.Report.DataSources.Add(other);
        state.BeginDataFieldDrag(other, other.Fields[0]);
        state.DrawPaletteItem(band, 1, 1, 100, 30);
        Assert.Contains("语法冲突", state.ErrorMessage);
        Assert.Same(existing, Assert.Single(band.Components));
        Assert.Equal(before, (existing.Width, existing.Height));
        Assert.False(state.HasPendingPaletteItem);
    }

    /// <summary>跨表字段和表名改动后，文本和表格中的限定引用跟随字典，原带同名字段与字符串示例不变。</summary>
    /// <returns>完成改名以及分步撤销检查的任务。</returns>
    [Fact]
    public async Task RenamingIndependentSourceUpdatesOnlyItsOwnReferences()
    {
        var (state, band, source, field) = Create();
        state.AddDataFieldText(source, field);
        var current = Assert.IsType<TextObject>(state.SelectedComponent);
        var other = new ReportDataSource { Name = "Info", Fields = [new() { Name = "Amount" }] };
        state.Report.DataSources.Add(other);
        state.AddDataFieldText(other, other.Fields[0]);
        var explicitText = Assert.IsType<TextObject>(state.SelectedComponent);
        explicitText.Expression += " + \"[Info.Amount]\"";
        state.AddDataFieldsLayout([(other, other.Fields[0])], DesignerDataFieldLayoutKind.Table);
        var cell = Assert.IsType<TableObject>(state.SelectedComponent).Rows[1].Cells[0];
        state.UpdateDataFieldName(other, other.Fields[0], "Total");
        state.UpdateDataSourceName(other, "Header");
        Assert.Equal("Orders", band.DataSourceName);
        Assert.Equal("[Orders.Amount]", current.Expression);
        Assert.Equal("[Header.Total] + \"[Info.Amount]\"", explicitText.Expression);
        Assert.Equal("[Header.Total]", cell.Expression);
        await state.UndoAsync();
        Assert.Equal("[Info.Total]", Assert.IsType<TableObject>(state.SelectedComponent).Rows[1].Cells[0].Expression);
        await state.UndoAsync();
        Assert.Equal("[Info.Amount]", Assert.IsType<TableObject>(state.SelectedComponent).Rows[1].Cells[0].Expression);
    }

    /// <summary>改名覆盖带属性、汇总、混排文字和组件自有来源。带点号的另一张表与静态标题保持不变。</summary>
    [Fact]
    public void QualifiedRenamePreservesLongerTableNameAndLiteralText()
    {
        var (state, band, source, field) = Create();
        state.Report.DataSources.Add(new() { Name = "Orders.Info", Fields = [new() { Name = "Amount" }] });
        state.BindDataSourceToBand(source, band);
        band.FilterExpression = "[Orders.Amount] > 1";
        state.Report.Totals.Add(new() { Name = "Sum1", EvaluatorBandName = band.Name, Expression = "[Orders.Amount]" });
        var text = new TextObject { Text = "金额 {Orders.Amount} / {Orders.Info.Amount}", Brackets = "{,}" };
        var title = new TextObject { Text = "[Orders.Amount]", AllowExpressions = false };
        band.Components.AddRange([text, title]);
        state.AddChart();
        var chart = Assert.IsType<ChartObject>(state.SelectedComponent);
        state.UpdateDataFieldName(source, field, "Value");
        state.UpdateDataSourceName(source, "明细");
        Assert.Equal("[明细.Value] > 1", band.FilterExpression);
        Assert.Equal("[明细.Value]", state.Report.Totals[0].Expression);
        Assert.Equal("[明细.Value]", chart.ValueExpression);
        Assert.Equal("金额 {明细.Value} / {Orders.Info.Amount}", text.Text);
        Assert.Equal("[Orders.Amount]", title.Text);
    }

    /// <summary>同名嵌套叶字段的点击、拖放与表格生成都插入完整路径，和fx候选保持一致。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AmbiguousPathsAreNotReducedToLeafName(bool table)
    {
        var (state, band, source, _) = Create();
        source.Fields = [new() { Name = "City", Path = "Patient.City" }, new() { Name = "City", Path = "Hospital.City" }];
        if (table)
        {
            state.AddDataFieldsLayout(source.Fields.Select(field => (source, field)), DesignerDataFieldLayoutKind.Table);
            var cells = Assert.IsType<TableObject>(Assert.Single(band.Components)).Rows[1].Cells;
            Assert.Equal("[Orders.Patient.City]", cells[0].Expression);
            Assert.Equal("[Orders.Hospital.City]", cells[1].Expression);
        }
        else
        {
            state.AddDataFieldText(source, source.Fields[0]);
            Assert.Equal("[Orders.Patient.City]", Assert.IsType<TextObject>(state.SelectedComponent).Expression);
        }
    }

    /// <summary>真实状态入口完成字段插入到正式HTML准备/渲染，不以只检查属性代替预览输出。</summary>
    [Fact]
    public async Task InsertedFieldUsesBoundSourceInRealPreview()
    {
        var (state, _, source, field) = Create();
        state.AddDataFieldText(source, field);
        string html = await state.PreviewHtmlAsync();
        Assert.Null(state.ErrorMessage);
        Assert.Contains("12.5", html);
        Assert.DoesNotContain("[Orders.Amount]", html);
    }
}
