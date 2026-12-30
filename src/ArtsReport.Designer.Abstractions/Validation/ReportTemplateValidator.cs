using System.Globalization;
using ArtsReport.Core;

namespace ArtsReport.Designer.Abstractions;

/// <summary>检查报表结构、名称、尺寸、边界和常用数据绑定错误。</summary>
public sealed partial class ReportTemplateValidator
{
    /// <summary>校验指定报表并返回全部问题；不会修改原模板。</summary>
    /// <param name="report">待校验报表。</param>
    /// <returns>按严重程度和结构顺序排列的问题集合。</returns>
    public IReadOnlyList<ReportValidationIssue> Validate(ReportDocument report)
        => Validate(report, useLegacyPageMargins: false);

    /// <summary>按设计器当前的版式校验页面、带及组件，不移动或裁切模板对象。</summary>
    /// <param name="report">待校验报表。</param>
    /// <param name="useLegacyPageMargins">旧版布局允许带内矩形部分延伸到纸面边距，容器内部仍按局部坐标校验。</param>
    /// <returns>按严重程度和结构顺序排列的问题集合。</returns>
    public IReadOnlyList<ReportValidationIssue> Validate(ReportDocument report, bool useLegacyPageMargins)
    {
        ArgumentNullException.ThrowIfNull(report);
        List<ReportValidationIssue> issues = [];
        if (report.Pages.Count == 0) Add(issues, ReportValidationSeverity.Error, "REPORT_NO_PAGE", "报表至少需要一个页面。", report.Name);
        ValidateUniqueNames(report, issues);
        ValidateDataConnections(report, issues);
        ValidateDataRelations(report, issues);
        foreach (ReportPage page in report.Pages) ValidatePage(report, page, issues, useLegacyPageMargins);
        return issues.OrderByDescending(item => item.Severity).ToArray();
    }

    private static void ValidateUniqueNames(ReportDocument report, List<ReportValidationIssue> issues)
    {
        IEnumerable<(string Name, string Path, string Id)> names = report.Pages.Select(page => (page.Name, $"页面/{page.Name}", page.Id))
            .Concat(report.Pages.SelectMany(page => page.Bands.Select(band => (band.Name, $"页面/{page.Name}/Band/{band.Name}", band.Id))))
            .Concat(report.Pages.SelectMany(page => page.Bands.SelectMany(band => EnumerateComponentPaths(band.Components, $"页面/{page.Name}/Band/{band.Name}"))));
        foreach (IGrouping<string, ReportStyle> duplicate in report.Styles.Where(style => !string.IsNullOrWhiteSpace(style.Name)).GroupBy(style => style.Name, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1))
        {
            Add(issues, ReportValidationSeverity.Error, "STYLE_NAME_DUPLICATE", $"样式名称“{duplicate.Key}”重复。", $"样式/{duplicate.Key}");
        }
        foreach (var duplicate in names.Where(item => !string.IsNullOrWhiteSpace(item.Name)).GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1))
        {
            foreach (var item in duplicate) Add(issues, ReportValidationSeverity.Error, "NAME_DUPLICATE", $"名称“{duplicate.Key}”在报表内重复。", item.Path, item.Id);
        }
    }

    private static void ValidateDataConnections(ReportDocument report, List<ReportValidationIssue> issues)
    {
        foreach (IGrouping<string, ReportDataConnection> duplicate in report.DataConnections.Where(item => !string.IsNullOrWhiteSpace(item.Name)).GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1))
            Add(issues, ReportValidationSeverity.Error, "CONNECTION_NAME_DUPLICATE", $"数据连接名称“{duplicate.Key}”重复。", $"数据连接/{duplicate.Key}");
        foreach (ReportDataConnection connection in report.DataConnections)
        {
            string path = $"数据连接/{connection.Name}";
            if (string.IsNullOrWhiteSpace(connection.Name)) Add(issues, ReportValidationSeverity.Error, "CONNECTION_NAME_EMPTY", "数据连接名称不能为空。", path);
            if (string.IsNullOrWhiteSpace(connection.Provider)) Add(issues, ReportValidationSeverity.Warning, "CONNECTION_PROVIDER_EMPTY", "数据连接未指定提供程序。", path);
            if (connection.CommandTimeout is < 0) Add(issues, ReportValidationSeverity.Error, "CONNECTION_TIMEOUT_INVALID", "命令超时不能为负数。", path);
        }
        foreach (ReportDataSource source in report.DataSources.Where(item => !string.IsNullOrWhiteSpace(item.ConnectionName)))
        {
            if (!report.DataConnections.Any(connection => string.Equals(connection.Name, source.ConnectionName, StringComparison.OrdinalIgnoreCase)))
                Add(issues, ReportValidationSeverity.Error, "CONNECTION_MISSING", $"数据源“{source.Name}”引用的数据连接“{source.ConnectionName}”不存在。", $"数据源/{source.Name}");
        }
    }
    private static void ValidateDataRelations(ReportDocument report, List<ReportValidationIssue> issues)
    {
        foreach (ReportDataRelation relation in report.DataRelations)
        {
            string path = $"数据关系/{relation.Name}";
            if (string.IsNullOrWhiteSpace(relation.Name)) Add(issues, ReportValidationSeverity.Error, "RELATION_NAME_EMPTY", "数据关系名称不能为空。", path);
            if (report.FindDataSource(relation.ParentDataSourceName) is null) Add(issues, ReportValidationSeverity.Error, "RELATION_PARENT_MISSING", $"找不到主数据源“{relation.ParentDataSourceName}”。", path);
            if (report.FindDataSource(relation.ChildDataSourceName) is null) Add(issues, ReportValidationSeverity.Error, "RELATION_CHILD_MISSING", $"找不到从数据源“{relation.ChildDataSourceName}”。", path);
            int parentCount = relation.ParentColumns.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;
            int childCount = relation.ChildColumns.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;
            if (parentCount == 0 || childCount == 0 || parentCount != childCount) Add(issues, ReportValidationSeverity.Error, "RELATION_COLUMNS_INVALID", "主从关系列不能为空且复合键列数必须一致。", path);
        }
        foreach (ReportDataSource source in report.DataSources)
        {
            foreach (var duplicate in source.Parameters.Where(item => !string.IsNullOrWhiteSpace(item.Name)).GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1))
                Add(issues, ReportValidationSeverity.Error, "DATA_PARAMETER_NAME_DUPLICATE", $"查询参数名称“{duplicate.Key}”重复。", $"数据源/{source.Name}/参数/{duplicate.Key}");
            foreach (ReportDataParameter parameter in source.Parameters)
            {
                if (string.IsNullOrWhiteSpace(parameter.Name)) Add(issues, ReportValidationSeverity.Error, "DATA_PARAMETER_NAME_EMPTY", "查询参数名称不能为空。", $"数据源/{source.Name}/参数");
                string path = $"数据源/{source.Name}/参数/{parameter.Name}";
                if (string.IsNullOrWhiteSpace(parameter.DataType)) Add(issues, ReportValidationSeverity.Error, "DATA_PARAMETER_TYPE_EMPTY", "查询参数类型不能为空。", path);
                if (parameter.Size < -1) Add(issues, ReportValidationSeverity.Error, "DATA_PARAMETER_SIZE_INVALID", "参数长度不能小于 -1。", path);
                if (!Enum.IsDefined(parameter.Direction)) Add(issues, ReportValidationSeverity.Error, "DATA_PARAMETER_DIRECTION_INVALID", "参数方向无效。", path);
            }
        }
    }
    /// <summary>为设计时高度输入和整单校验提供相同的规则。页眉页脚和分组头尾可只承载子带、分组边界或基线横线。</summary>
    /// <param name="band">拟调整的报表带。仅读取类型和直接组件，不改变原始高度。</param>
    /// <param name="height">待确认的毫米高度。</param>
    /// <returns>合法返回空，否则返回可在设计器中显示的错误说明。</returns>
    public static string? GetBandHeightError(ReportBand band, double height)
    {
        ArgumentNullException.ThrowIfNull(band);
        if (!double.IsFinite(height) || height < 0) return "报表带高度必须为非负有限数。";
        if (height > 0) return null;
        // 水平分隔线的两个端点都在零位，不额外占行。隐藏状态可能由打印规则改变，不能据此忽略带内其他对象。
        if (band.Kind is ReportBandKind.PageHeader or ReportBandKind.PageFooter or ReportBandKind.GroupHeader or ReportBandKind.GroupFooter
            && band.Components.All(item => item is LineObject { Top: 0, Height: 0 } line
                && double.IsFinite(line.Left) && double.IsFinite(line.Width) && line.Width != 0))
            return null;
        return "报表带高度必须大于零。仅空白或只含基线横线的页眉、页脚、分组头和分组尾允许零高度。";
    }

    private static void ValidatePage(ReportDocument report, ReportPage page, List<ReportValidationIssue> issues, bool useLegacyPageMargins)
    {
        string pagePath = $"页面/{page.Name}";
        if (page.Settings.Width <= 0 || page.Settings.Height <= 0) Add(issues, ReportValidationSeverity.Error, "PAGE_SIZE_INVALID", "页面宽高必须大于零。", pagePath, page.Id);
        double contentWidth = Math.Max(0, page.Settings.Width - page.Settings.LeftMargin - page.Settings.RightMargin);
        foreach (ReportBand band in page.Bands)
        {
            string bandPath = $"{pagePath}/Band/{band.Name}";
            if (GetBandHeightError(band, band.Height) is string heightError)
                Add(issues, ReportValidationSeverity.Error, "BAND_HEIGHT_INVALID", heightError, bandPath, band.Id);
            if (band.MaxRows < 0) Add(issues, ReportValidationSeverity.Error, "BAND_MAX_ROWS_INVALID", "DataBand 最大记录数不能小于零；零表示不限制。", bandPath, band.Id);
            if (band.RowCount < 0) Add(issues, ReportValidationSeverity.Error, "BAND_ROW_COUNT_INVALID", "虚拟 DataBand 行数不能小于零；零表示默认输出一次。", bandPath, band.Id);
            if (band.ColumnCount < 1) Add(issues, ReportValidationSeverity.Error, "BAND_COLUMN_COUNT_INVALID", "DataBand 分栏数必须大于或等于 1。", bandPath, band.Id);
            if (band.ColumnWidth < 0) Add(issues, ReportValidationSeverity.Error, "BAND_COLUMN_WIDTH_INVALID", "DataBand 栏宽不能小于零；零表示自动均分。", bandPath, band.Id);
            if (band.ColumnCount > 1 && band.ColumnWidth > 0 && band.ColumnWidth * band.ColumnCount > contentWidth + .01) Add(issues, ReportValidationSeverity.Warning, "BAND_COLUMNS_OVERFLOW", "DataBand 分栏总宽度超过页面内容区域。", bandPath, band.Id);
            if (!string.IsNullOrWhiteSpace(band.DataSourceName) && report.FindDataSource(band.DataSourceName) is null) Add(issues, ReportValidationSeverity.Error, "DATA_SOURCE_MISSING", $"找不到数据源“{band.DataSourceName}”。", bandPath, band.Id);
            if (!string.IsNullOrWhiteSpace(band.ParentBandName) && !page.Bands.Any(item => string.Equals(item.Name, band.ParentBandName, StringComparison.OrdinalIgnoreCase))) Add(issues, ReportValidationSeverity.Error, "PARENT_BAND_MISSING", $"找不到主 Band“{band.ParentBandName}”。", bandPath, band.Id);
            if (!string.IsNullOrWhiteSpace(band.RelationName) && !report.DataRelations.Any(relation => string.Equals(relation.Name, band.RelationName, StringComparison.OrdinalIgnoreCase))) Add(issues, ReportValidationSeverity.Error, "BAND_RELATION_MISSING", $"找不到数据关系“{band.RelationName}”。", bandPath, band.Id);
            ValidateFieldOverlaps(report, band.Components, bandPath, issues);
            foreach (ReportComponent component in band.Components)
            {
                ValidateComponent(report, component, contentWidth, band.Height, bandPath, false, issues,
                    useLegacyPageMargins ? (page, band) : null);
            }
        }
    }

    /// <summary>递归校验组件及容器后代，后代始终按直接父容器局部尺寸判断边界。</summary>
    private static void ValidateComponent(ReportDocument report, ReportComponent component, double parentWidth, double parentHeight,
        string parentPath, bool parentIsContainer, List<ReportValidationIssue> issues, (ReportPage Page, ReportBand Band)? legacyParent = null)
    {
        string path = $"{parentPath}/组件/{component.Name}";
        for (int index = 0; index < component.ConditionalFormats.Count; index++)
            if (component.ConditionalFormats[index].GetValidationError() is string error)
                Add(issues, ReportValidationSeverity.Error, "COMPONENT_HIGHLIGHT_INVALID", error, $"{path}/条件[{index}]", component.Id);
        if (!string.IsNullOrWhiteSpace(component.StyleName) && !report.Styles.Any(style => string.Equals(style.Name, component.StyleName, StringComparison.OrdinalIgnoreCase)))
            Add(issues, ReportValidationSeverity.Warning, "STYLE_MISSING", $"找不到样式“{component.StyleName}”。", path, component.Id);
        // 直线的宽高是有方向的位移，允许其中一个轴为零。其他组件仍要求正面积。
        if (component is LineObject)
        {
            if (!double.IsFinite(component.Width) || !double.IsFinite(component.Height) || (component.Width == 0 && component.Height == 0))
                Add(issues, ReportValidationSeverity.Error, "COMPONENT_SIZE_INVALID", "直线位移必须是有限数，且起点和终点不能重合。", path, component.Id);
        }
        else if (component.Width <= 0 || component.Height <= 0)
            Add(issues, ReportValidationSeverity.Error, "COMPONENT_SIZE_INVALID", "组件宽高必须大于零。", path, component.Id);
        bool outside = component.Left < 0 || component.Top < 0 || component.Left + component.Width > parentWidth + 0.01 || component.Top + component.Height > parentHeight + 0.01
            || component is LineObject && (component.Left > parentWidth + 0.01 || component.Top > parentHeight + 0.01
                || component.Left + component.Width < -0.01 || component.Top + component.Height < -0.01);
        if (outside && !(legacyParent is { } parent && FitsLegacyPageMargins(component, parent.Page, parent.Band, parentWidth)))
        {
            string code = parentIsContainer ? "COMPONENT_OUT_OF_CONTAINER" : "COMPONENT_OUT_OF_BOUNDS";
            string message = parentIsContainer ? "组件超出直接父容器边界。" : "组件超出 Band 或页面内容区域。";
            Add(issues, ReportValidationSeverity.Warning, code, message, path, component.Id);
        }
        if (component is TextObject text && string.IsNullOrWhiteSpace(text.Text) && string.IsNullOrWhiteSpace(text.Expression)) Add(issues, ReportValidationSeverity.Warning, "TEXT_EMPTY", "文本组件没有文本或表达式。", path, component.Id);
        if (component is TextObject formattedText && formattedText.NumberFormat?.GetValidationError() is string numberError)
            Add(issues, ReportValidationSeverity.Error, "TEXT_NUMBER_FORMAT_INVALID", numberError, path, component.Id);
        if (component is TextObject valueText && valueText.ValueFormat?.GetValidationError(valueText.NumberFormat) is string valueError)
            Add(issues, ReportValidationSeverity.Error, "TEXT_VALUE_FORMAT_INVALID", valueError, path, component.Id);
        if (component is TextObject positionedText) ValidateAdditionalFormats(positionedText.AdditionalFormats, path, component.Id, issues);
        if (component is MatrixObject matrix) ValidateMatrix(matrix, path, issues);
        if (component is TableObject headerTable && headerTable.HeaderRowCount < 0)
            Add(issues, ReportValidationSeverity.Error, "TABLE_HEADER_ROWS_INVALID", "固定表头行数必须为非负整数，留空兼容旧单行配置。", path, component.Id);
        if (component is TableObject horizontalTable)
        {
            if (horizontalTable.HeaderColumnCount < 0 || !Enum.IsDefined(horizontalTable.PageOrder))
                Add(issues, ReportValidationSeverity.Error, "TABLE_HORIZONTAL_PAGINATION_INVALID", "固定重复列数必须为非负整数，分页顺序必须有效。", path, component.Id);
            if (horizontalTable.HorizontalPagination && horizontalTable.PageOrder == ReportTablePageOrder.Wrapped
                && (!horizontalTable.ScriptEvents.Any(binding => binding.EventName == "ManualBuild" && !string.IsNullOrWhiteSpace(binding.Code))
                    || !double.IsFinite(horizontalTable.WrappedGap) || horizontalTable.WrappedGap < 0))
                Add(issues, ReportValidationSeverity.Error, "TABLE_WRAPPED_UNSUPPORTED", "同页绕排需要按列构建的动态表格和非负有限的间距。", path, component.Id);
        }
        if (component is TableObject table)
            for (int row = 0; row < table.Rows.Count; row++)
            {
                TableRow definition = table.Rows[row];
                if (definition.KeepRows < 0 || definition.KeepRows > table.Rows.Count - row)
                    Add(issues, ReportValidationSeverity.Error, "TABLE_ROW_PAGINATION_INVALID", "连续保留行数必须为非负整数且不能超出剩余行数（包含当前行）。", $"{path}/行[{row}]", table.Id);
                if (!double.IsFinite(definition.Height) || definition.Height < 0 || !double.IsFinite(definition.MinHeight) || definition.MinHeight < 0
                    || (definition.MaxHeight is { } maximum && (!double.IsFinite(maximum) || maximum < definition.MinHeight)))
                    Add(issues, ReportValidationSeverity.Error, "TABLE_ROW_SIZE_INVALID", "行高与最小高度必须为非负有限毫米值，最大高度不能小于最小高度；最大值留空表示不限。", $"{path}/行[{row}]", table.Id);
                for (int column = 0; column < table.Rows[row].Cells.Count; column++)
                    ValidateCellConditions(table.Rows[row].Cells[column], $"{path}/单元格[{row},{column}]", table.Id, true, issues);
            }
        if (component is TableObject columnTable)
            for (int column = 0; column < columnTable.Columns.Count; column++)
            {
                TableColumn definition = columnTable.Columns[column];
                if (definition.KeepColumns < 0)
                    Add(issues, ReportValidationSeverity.Error, "TABLE_COLUMN_PAGINATION_INVALID", "连续保留列数必须为非负整数（包含当前列）。", $"{path}/列[{column}]", columnTable.Id);
                if (!double.IsFinite(definition.Width) || !double.IsFinite(definition.MinWidth) || definition.MinWidth < 0
                    || (definition.MaxWidth is { } maximum && (!double.IsFinite(maximum) || maximum < definition.MinWidth)))
                    Add(issues, ReportValidationSeverity.Error, "TABLE_COLUMN_SIZE_INVALID", "列宽与下限必须有限且下限非负，最大列宽不能小于最小列宽；最大值留空表示不限。", $"{path}/列[{column}]", columnTable.Id);
            }
        if (component is ChartObject chart)
        {
            if (string.IsNullOrWhiteSpace(chart.ValueExpression) && !chart.Series.Any(series => !string.IsNullOrWhiteSpace(series.ValueExpression))) Add(issues, ReportValidationSeverity.Warning, "CHART_VALUE_EMPTY", "图表未配置数值表达式或有效数据系列。", path, component.Id);
            if (chart.ValueAxisMinimum is not null && chart.ValueAxisMaximum is not null && chart.ValueAxisMinimum >= chart.ValueAxisMaximum) Add(issues, ReportValidationSeverity.Error, "CHART_AXIS_RANGE_INVALID", "图表数值轴最小值必须小于最大值。", path, component.Id);
            if (chart.ValueAxisMajorUnit is <= 0 || chart.ValueAxisMinorUnit is <= 0) Add(issues, ReportValidationSeverity.Error, "CHART_AXIS_UNIT_INVALID", "图表数值轴主刻度和次刻度间隔必须大于零。", path, component.Id);
        }
        if (component is ContainerObject container)
            foreach (ReportComponent child in container.Components)
                ValidateComponent(report, child, container.Width, container.Height, path, true, issues);
    }

    /// <summary>静态检查交叉表配置，不执行表达式、不连接数据源，也不修改原模型。</summary>
    private static void ValidateMatrix(MatrixObject matrix, string path, List<ReportValidationIssue> issues)
    {
        if (!double.IsFinite(matrix.RowHeaderMinWidth) || matrix.RowHeaderMinWidth < 0)
            Add(issues, ReportValidationSeverity.Error, "MATRIX_HEADER_WIDTH_INVALID", "Matrix 行标题最小列宽必须是非负有限毫米数值。", path, matrix.Id);
        if (!double.IsFinite(matrix.DataColumnMinWidth) || matrix.DataColumnMinWidth < 0)
            Add(issues, ReportValidationSeverity.Error, "MATRIX_DATA_WIDTH_INVALID", "Matrix 数值最小列宽必须是非负有限毫米数值。", path, matrix.Id);
        ValidateMatrixColumnSizes(matrix, path, issues);
        ValidateMatrixAppearance(matrix, path, issues);
        ValidateMatrixDimensions(matrix.RowDimensions, matrix.RowExpression, "行", "MATRIX_ROW_EMPTY", matrix.Id, path, issues);
        ValidateMatrixDimensions(matrix.ColumnDimensions, matrix.ColumnExpression, "列", "MATRIX_COLUMN_EMPTY", matrix.Id, path, issues);
        if (!Enum.IsDefined(matrix.AggregateKind))
            Add(issues, ReportValidationSeverity.Error, "MATRIX_AGGREGATE_INVALID", "Matrix 聚合方式无效。", path, matrix.Id);
        else if (matrix.AggregateKind != MatrixAggregateKind.Count && string.IsNullOrWhiteSpace(matrix.ValueExpression))
            Add(issues, ReportValidationSeverity.Warning, "MATRIX_VALUE_EMPTY", "Matrix 未配置数值表达式；仅 Count 聚合允许省略。", path, matrix.Id);
        if (!string.IsNullOrWhiteSpace(matrix.ValueFormat))
        {
            // 生产聚合值类型是double；不能用整数探测D2，也不能把Excel格式当作.NET格式校验。
            try { _ = 0d.ToString(matrix.ValueFormat, CultureInfo.CurrentCulture); }
            catch (FormatException)
            {
                Add(issues, ReportValidationSeverity.Error, "MATRIX_VALUE_FORMAT_INVALID", "Matrix 数值显示格式无效，请使用适用于浮点数的 .NET 格式，如 N2 或 0.0%。", path, matrix.Id);
            }
        }
        for (int index = 0; index < matrix.CellStyleRules.Count; index++)
        {
            MatrixCellStyleRule rule = matrix.CellStyleRules[index];
            string rulePath = $"{path}/条件单元格样式[{index}]";
            if (string.IsNullOrWhiteSpace(rule.Name)) Add(issues, ReportValidationSeverity.Warning, "MATRIX_STYLE_NAME_EMPTY", "Matrix 条件单元格样式名称不能为空。", rulePath, matrix.Id);
            if (rule.MinimumValue is not null && rule.MaximumValue is not null && rule.MinimumValue > rule.MaximumValue) Add(issues, ReportValidationSeverity.Error, "MATRIX_STYLE_RANGE_INVALID", "Matrix 条件单元格样式的最小值不能大于最大值。", rulePath, matrix.Id);
        }
    }

    /// <summary>静态检查角色列模板的数量及毫米约束，不执行数据或改变模板，错误路径指向具体列角色。</summary>
    private static void ValidateMatrixColumnSizes(MatrixObject matrix, string path, List<ReportValidationIssue> issues)
    {
        if (matrix.ColumnSizes is not MatrixColumnSizeTemplate sizes) return;
        int count = matrix.RowDimensions.Count(dimension => !string.IsNullOrWhiteSpace(dimension.Expression));
        if (count == 0 && !string.IsNullOrWhiteSpace(matrix.RowExpression)) count = 1;
        if (sizes.RowHeaders.Count != count)
            Add(issues, ReportValidationSeverity.Error, "MATRIX_COLUMN_TEMPLATE_COUNT_INVALID", "Matrix 手工标题列数量与有效行维度不一致。", path, matrix.Id);
        var columns = sizes.RowHeaders.Select((size, index) => (Size: size, Minimum: matrix.RowHeaderMinWidth, Role: $"行标题[{index}]"))
            .Concat(sizes.Subtotals.Select((size, index) => (Size: size, Minimum: matrix.DataColumnMinWidth, Role: $"列小计[{index}]")))
            .Append((Size: sizes.Detail, Minimum: matrix.DataColumnMinWidth, Role: "明细"));
        if (sizes.Total is not null) columns = columns.Append((Size: sizes.Total, Minimum: matrix.DataColumnMinWidth, Role: "总计"));
        foreach (var column in columns)
        {
            MatrixColumnSize size = column.Size;
            string rolePath = $"{path}/手工列尺寸/{column.Role}";
            if (new[] { size.Width, size.MinWidth, size.MaxWidth }.Any(value => !double.IsFinite(value) || value < 0))
                Add(issues, ReportValidationSeverity.Error, "MATRIX_COLUMN_SIZE_INVALID", "Matrix 手工列尺寸必须是非负有限毫米数值。", rolePath, matrix.Id);
            else if (size.MaxWidth > 0 && size.MaxWidth < Math.Max(size.MinWidth, column.Minimum))
                Add(issues, ReportValidationSeverity.Error, "MATRIX_COLUMN_SIZE_RANGE_INVALID", "Matrix 列最大宽度小于有效最小宽度。", rolePath, matrix.Id);
        }
    }

    /// <summary>按布局的空表达式过滤及旧属性回退契约检查维度，仅检查实际参与布局的排序配置。</summary>
    private static void ValidateMatrixDimensions(IReadOnlyList<MatrixDimensionDefinition> dimensions, string? legacyExpression,
        string axis, string emptyCode, string objectId, string path, List<ReportValidationIssue> issues)
    {
        bool hasDimension = false;
        for (int index = 0; index < dimensions.Count; index++)
        {
            MatrixDimensionDefinition dimension = dimensions[index];
            if (string.IsNullOrWhiteSpace(dimension.Expression)) continue;
            hasDimension = true;
            if (!Enum.IsDefined(dimension.SortDirection))
                Add(issues, ReportValidationSeverity.Error, "MATRIX_SORT_INVALID", $"Matrix {axis}维度排序方向无效。", $"{path}/{axis}维度[{index}]", objectId);
        }
        if (!hasDimension && string.IsNullOrWhiteSpace(legacyExpression))
            Add(issues, ReportValidationSeverity.Warning, emptyCode, $"Matrix 未配置{axis}维度。", path, objectId);
    }

    /// <summary>递归枚举组件名称和结构路径，使嵌套对象也参与全报表唯一名称校验。</summary>
    private static IEnumerable<(string Name, string Path, string Id)> EnumerateComponentPaths(IEnumerable<ReportComponent> components, string parentPath)
    {
        foreach (ReportComponent component in components)
        {
            string path = $"{parentPath}/组件/{component.Name}";
            yield return (component.Name, path, component.Id);
            if (component is not ContainerObject container) continue;
            foreach (var child in EnumerateComponentPaths(container.Components, path))
                yield return child;
        }
    }

    private static void Add(List<ReportValidationIssue> issues, ReportValidationSeverity severity, string code, string message, string path, string? objectId = null) =>
        issues.Add(new ReportValidationIssue { Severity = severity, Code = code, Message = message, Path = path, ObjectId = objectId });
}
