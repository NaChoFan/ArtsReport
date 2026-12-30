using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>在设计器内暂存按字段新建的矩阵方案。选择字段不改动报表，应用时一次写入全部分组、指标和汇总。</summary>
/// <param name="source">在当前报表中选定的源。每次切换源都使用一份新方案。</param>
internal sealed class DesignerMatrixSetup(ReportDataSource source)
{
    /// <summary>获取待绑定的实际数据源，避免撤销后把已失效的同名源写回模板。</summary>
    internal ReportDataSource Source { get; } = source;

    /// <summary>获取或设置首级行字段引用。留空时只按列分组。</summary>
    internal string Row { get; set; } = "";

    /// <summary>获取或设置行内子级字段引用。未选首级行字段时忽略。</summary>
    internal string ChildRow { get; set; } = "";

    /// <summary>获取或设置首级列字段引用。留空时只按行分组。</summary>
    internal string Column { get; set; } = "";

    /// <summary>获取或设置列内子级字段引用。未选首级列字段时忽略。</summary>
    internal string ChildColumn { get; set; } = "";

    /// <summary>获取或设置第一项指标字段引用，计数时不要求数值字段。</summary>
    internal string Value { get; set; } = "";

    /// <summary>获取或设置第一项指标的聚合方式。</summary>
    internal MatrixAggregateKind Aggregate { get; set; } = MatrixAggregateKind.Sum;

    /// <summary>获取或设置是否为同一分组同时输出第二项指标。</summary>
    internal bool HasSecondMeasure { get; set; }

    /// <summary>获取或设置第二项指标的字段引用。</summary>
    internal string SecondValue { get; set; } = "";

    /// <summary>获取或设置第二项指标的聚合方式，可与第一项独立选择。</summary>
    internal MatrixAggregateKind SecondAggregate { get; set; } = MatrixAggregateKind.Count;

    /// <summary>获取或设置同一分组的两个指标是否横向排列。</summary>
    internal bool SideBySide { get; set; }

    /// <summary>获取或设置是否在实际存在的分组轴上输出总计。</summary>
    internal bool Totals { get; set; } = true;

    /// <summary>获取或设置是否在每个多级分组中输出父级小计。</summary>
    internal bool Subtotals { get; set; } = true;

    /// <summary>获取当前源可用的唯一字段引用。遇到重名叶字段使用完整路径，仍有歧义的字段不提供选择。</summary>
    internal Dictionary<string, ReportDataField> Fields => Source.Fields
        .Where(field => field.Enabled && !string.IsNullOrWhiteSpace(field.Name))
        .GroupBy(field => DesignerExpressionCatalog.FieldSnippet(Source, field), StringComparer.OrdinalIgnoreCase)
        .Where(group => group.Key.Length > 0 && group.Count() == 1)
        .ToDictionary(group => group.Key, group => group.Single());

    /// <summary>校验分组层级、聚合所需字段以及选择后可能被删除或禁用的字段。</summary>
    /// <param name="fields">当前可选的字段引用及定义。</param>
    /// <returns>可直接显示的错误，输入有效时为空字符串。</returns>
    internal string Validate(IReadOnlyDictionary<string, ReportDataField> fields)
    {
        if (Row.Length == 0 && Column.Length == 0) return "请至少选择一个行或列分组字段。";
        if (Row.Length > 0 && Row == ChildRow || Column.Length > 0 && Column == ChildColumn)
            return "同一方向的两级分组需要选择不同字段。";
        if (Row.Length > 0 && (!fields.ContainsKey(Row) || ChildRow.Length > 0 && !fields.ContainsKey(ChildRow)) ||
            Column.Length > 0 && (!fields.ContainsKey(Column) || ChildColumn.Length > 0 && !fields.ContainsKey(ChildColumn)))
            return "分组字段不可用，请重新选择。";
        if (!Enum.IsDefined(Aggregate) || Aggregate != MatrixAggregateKind.Count && !fields.ContainsKey(Value) ||
            HasSecondMeasure && (!Enum.IsDefined(SecondAggregate) || SecondAggregate != MatrixAggregateKind.Count && !fields.ContainsKey(SecondValue)))
            return "请为每个非计数指标选择数值字段。";
        return "";
    }

    /// <summary>把有效方案应用到当前选中的矩阵。重建分组时同步更新兼容表达式和样式槽，所有修改可一次撤销。</summary>
    /// <param name="state">持有当前报表及编辑历史的设计器。</param>
    /// <param name="matrix">打开配置时选中的矩阵。</param>
    /// <returns>成功提交时为真，过期选择或无效输入不会修改撤销历史。</returns>
    internal bool Apply(DesignerState state, MatrixObject matrix)
    {
        var fields = Fields;
        if (!ReferenceEquals(state.SelectedComponent, matrix) || !Source.Enabled || !state.Report.DataSources.Contains(Source)
            || Validate(fields).Length != 0) return false;

        var first = CreateMeasure(fields, Value, Aggregate);
        state.CaptureEditSnapshot();
        if (!string.Equals(matrix.DataSourceName, Source.Name, StringComparison.OrdinalIgnoreCase)) matrix.FilterExpression = null;
        matrix.DataSourceName = Source.Name;
        matrix.RowDimensions = CreateAxis(fields, Row, ChildRow);
        matrix.ColumnDimensions = CreateAxis(fields, Column, ChildColumn);
        matrix.RowExpression = matrix.RowDimensions[0].Expression;
        matrix.ColumnExpression = matrix.ColumnDimensions[0].Expression;
        matrix.CornerText = matrix.RowDimensions[0].Title ?? first.Title;
        matrix.ShowRowTotals = Totals && Column.Length > 0;
        matrix.ShowColumnTotals = Totals && Row.Length > 0;
        matrix.ShowSubtotals = Subtotals && matrix.RowDimensions.Count > 1;
        matrix.ShowColumnSubtotals = Subtotals && matrix.ColumnDimensions.Count > 1;
        matrix.SteppedRows = false;
        matrix.Advanced = null;
        matrix.ShowChildMonthNames = false;
        matrix.ColumnComparisons.Clear();
        matrix.ValueExpression = first.ValueExpression;
        matrix.AggregateKind = first.AggregateKind;
        matrix.RowMeasures.Clear();
        matrix.MeasuresSideBySide = HasSecondMeasure && SideBySide;
        if (HasSecondMeasure)
        {
            var second = CreateMeasure(fields, SecondValue, SecondAggregate);
            if (string.Equals(first.Title, second.Title, StringComparison.OrdinalIgnoreCase)) second.Title += " (2)";
            matrix.RowMeasures.Add(first);
            matrix.RowMeasures.Add(second);
        }
        DesignerMatrixRoleTemplates.Synchronize(matrix);
        state.MarkChanged();
        return true;
    }

    /// <summary>只有当前源的单层行列分组具备稳定的首行上下文。无字段的旧版维度也必须存在有效的兼容表达式。</summary>
    /// <param name="matrix">已应用分组的矩阵。</param>
    /// <returns>行列各有一个实际维度且来源匹配时为真。</returns>
    internal bool CanEditHeaderPictures(MatrixObject matrix) =>
        string.Equals(matrix.DataSourceName, Source.Name, StringComparison.OrdinalIgnoreCase)
        && (matrix.RowDimensions.Count == 0 ? !string.IsNullOrWhiteSpace(matrix.RowExpression)
            : matrix.RowDimensions.Count == 1 && !string.IsNullOrWhiteSpace(matrix.RowDimensions[0].Expression))
        && (matrix.ColumnDimensions.Count == 0 ? !string.IsNullOrWhiteSpace(matrix.ColumnExpression)
            : matrix.ColumnDimensions.Count == 1 && !string.IsNullOrWhiteSpace(matrix.ColumnDimensions[0].Expression));

    /// <summary>定位第一层动态标题格，角区、明细值和合计格不参与字段图片选择。</summary>
    /// <param name="matrix">当前矩阵。</param>
    /// <param name="row">为真时定位行标题，为假时定位列标题。</param>
    /// <returns>尚未启用角色外观时返回空引用。</returns>
    internal static TableCell? HeaderCell(MatrixObject matrix, bool row) => row
        ? matrix.Appearance?.Detail.RowHeaders.FirstOrDefault()
        : matrix.Appearance?.Headers.FirstOrDefault()?.Detail;

    /// <summary>单独修改一格的图片字段，保留导入图片的位置和大小。新图片使用 6 毫米方框并为标题文字预留空间。</summary>
    /// <param name="state">负责撤销和重新预览的设计器。</param>
    /// <param name="matrix">当前选中的单层矩阵。</param>
    /// <param name="row">为真时编辑行标题，否则编辑列标题。</param>
    /// <param name="key">当前源的字段引用，空字符串表示移除图片。</param>
    /// <returns>完成修改时为真。不会用一个选择覆盖多张原生图片或其他子对象。</returns>
    internal bool SetHeaderPicture(DesignerState state, MatrixObject matrix, bool row, string key)
    {
        if (!ReferenceEquals(state.SelectedComponent, matrix) || !Source.Enabled || !state.Report.DataSources.Contains(Source)
            || !CanEditHeaderPictures(matrix) || key.Length > 0 && !Fields.ContainsKey(key)) return false;
        var cell = HeaderCell(matrix, row);
        var previous = cell?.Components.FirstOrDefault();
        if (cell?.Components.Count > 1 || previous is not null && previous is not PictureObject { SourceKind: PictureSourceKind.DataField }
            || previous is null && key.Length == 0) return false;
        state.CaptureEditSnapshot();
        if (key.Length == 0) cell!.Components.RemoveAt(0);
        else if (previous is PictureObject existing) existing.Source = key.Trim('[', ']');
        else
        {
            matrix.Appearance ??= new();
            DesignerMatrixRoleTemplates.Synchronize(matrix);
            cell = HeaderCell(matrix, row)!;
            var style = row ? matrix.Appearance.Detail : matrix.Appearance.Headers[0];
            double height = style.MaxHeight > 0 ? Math.Min(style.MaxHeight, 8) : 8;
            style.MinHeight = Math.Max(style.MinHeight, height);
            style.Height = Math.Max(style.Height, height);
            cell.Padding ??= new();
            cell.Padding.Left = Math.Max(cell.Padding.Left, height);
            if (row) matrix.RowHeaderMinWidth = Math.Max(matrix.RowHeaderMinWidth, 15);
            else matrix.DataColumnMinWidth = Math.Max(matrix.DataColumnMinWidth, 15);
            cell.Components.Add(new PictureObject
            {
                Name = matrix.Name + (row ? "RowPicture" : "ColumnPicture"),
                SourceKind = PictureSourceKind.DataField, Source = key.Trim('[', ']'),
                Left = height / 8, Top = height / 8, Width = height * .75, Height = height * .75,
                SizeMode = PictureSizeMode.Contain,
            });
        }
        state.MarkChanged();
        return true;
    }

    /// <summary>构造一至两级分组。未选方向复用原生单轴矩阵的空白常量组，仍让另一方向的每一项聚合全部记录。</summary>
    /// <param name="fields">已校验的候选字段。</param>
    /// <param name="parent">首级字段引用，留空代表不在本方向分组。</param>
    /// <param name="child">子级字段引用，留空代表仅一级。</param>
    /// <returns>可直接参与布局的维度集合。</returns>
    private static List<MatrixDimensionDefinition> CreateAxis(IReadOnlyDictionary<string, ReportDataField> fields, string parent, string child)
    {
        if (parent.Length == 0) return [new() { Expression = "\" \"" }];
        return new[] { parent, child }.Where(key => key.Length > 0).Select(key => new MatrixDimensionDefinition
        {
            Expression = key,
            Title = Caption(fields[key]),
            SortDirection = ReportSortDirection.Ascending,
        }).ToList();
    }

    /// <summary>创建使用实际字段标识的聚合定义。计数只统计记录条数，不绑定先前选中的数值字段。</summary>
    /// <param name="fields">已校验的候选字段。</param>
    /// <param name="value">数值字段引用。</param>
    /// <param name="aggregate">独立的聚合方式。</param>
    /// <returns>可写入单指标或多指标的定义。</returns>
    private static MatrixMeasureDefinition CreateMeasure(IReadOnlyDictionary<string, ReportDataField> fields, string value, MatrixAggregateKind aggregate)
        => new()
        {
            Title = aggregate == MatrixAggregateKind.Count ? "记录数" : Caption(fields[value]),
            ValueExpression = aggregate == MatrixAggregateKind.Count ? null : value,
            AggregateKind = aggregate,
        };

    /// <summary>选择用户可识别的字段标题，绑定表达式仍保留源名称和字段内部名。</summary>
    /// <param name="field">选定的字段。</param>
    /// <returns>字段显示名或内部名。</returns>
    internal static string Caption(ReportDataField field) => string.IsNullOrWhiteSpace(field.DisplayName) ? field.Name : field.DisplayName;
}
