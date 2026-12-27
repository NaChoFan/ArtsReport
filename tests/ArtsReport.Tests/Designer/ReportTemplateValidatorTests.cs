using ArtsReport.Core;
using ArtsReport.Designer.Abstractions;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer;

/// <summary>包含设计器模板校验器的结构和状态集成测试。</summary>
public sealed class ReportTemplateValidatorTests
{
    /// <summary>验证重复名称、缺失数据源、无效尺寸和越界组件均可准确定位。</summary>
    [Fact]
    public void ValidatorFindsCommonTemplateProblems()
    {
        ReportDocument report = new()
        {
            Pages = [new ReportPage { Name = "Page1", Bands = [new ReportBand
            {
                Name = "Data1", Height = 10, DataSourceName = "Missing", MaxRows = -1, RowCount = -2, ColumnCount = 0, ColumnWidth = -1,
                Components = [new TextObject { Name = "Same", Width = 0, Height = 5 }, new TextObject { Name = "Same", Left = 500, Width = 20, Height = 8, Text = "越界" }],
            }] }],
        };
        IReadOnlyList<ReportValidationIssue> issues = new ReportTemplateValidator().Validate(report);
        Assert.Contains(issues, issue => issue.Code == "NAME_DUPLICATE");
        Assert.Contains(issues, issue => issue.Code == "DATA_SOURCE_MISSING");
        Assert.Contains(issues, issue => issue.Code == "BAND_MAX_ROWS_INVALID");
        Assert.Contains(issues, issue => issue.Code == "BAND_ROW_COUNT_INVALID");
        Assert.Contains(issues, issue => issue.Code == "BAND_COLUMN_COUNT_INVALID");
        Assert.Contains(issues, issue => issue.Code == "BAND_COLUMN_WIDTH_INVALID");
        Assert.Contains(issues, issue => issue.Code == "COMPONENT_SIZE_INVALID");
        Assert.Contains(issues, issue => issue.Code == "COMPONENT_OUT_OF_BOUNDS");
        Assert.All(issues, issue => Assert.False(string.IsNullOrWhiteSpace(issue.Path)));
    }

    /// <summary>验证设计器可以保存校验结果并生成中文汇总消息。</summary>
    [Fact]
    public void DesignerStateExposesValidationResults()
    {
        DesignerState state = new();
        state.Report.Pages[0].Bands[0].Components.Add(new TextObject { Name = "Empty", Width = 10, Height = 5 });
        state.ValidateReport();
        Assert.Contains(state.ValidationIssues, issue => issue.Code == "TEXT_EMPTY");
        Assert.Contains("警告", state.StatusMessage, StringComparison.Ordinal);
    }

    /// <summary>验证样式重命名、复制、应用和删除均维护递归组件引用及继承语义。</summary>
    [Fact]
    public void DesignerStateManagesGlobalStyleLibrary()
    {
        DesignerState state = new();
        state.AddReportStyle();
        ReportStyle style = Assert.Single(state.Report.Styles);
        state.RenameReportStyle(style, "标题");
        state.UpdateReportStyle(style, item => { item.FontSize = 16; item.Bold = true; item.BorderLines = ReportBorderLines.All; item.BorderColor = "#336699"; item.BorderWidth = 2; item.ApplyFill = false; });
        state.AddText();
        TextObject text = Assert.IsType<TextObject>(state.SelectedComponent);
        text.FontSize = 9;
        text.Foreground = "#ff0000";
        text.Background = "#eeeeee";
        text.BorderLines = ReportBorderLines.Left;
        state.ApplyReportStyle(style);
        Assert.Equal("标题", text.StyleName);
        Assert.Null(text.FontSize);
        Assert.Null(text.Foreground);
        Assert.Equal("#eeeeee", text.Background);
        Assert.Equal(ReportBorderLines.None, text.BorderLines);

        TextObject nested = new() { Name = "Nested", StyleName = "标题", Width = 20, Height = 5 };
        state.Report.Pages[0].Bands[0].Components.Add(new ContainerObject { Name = "Container", Width = 30, Height = 10, Components = [nested] });
        state.RenameReportStyle(style, "主标题");
        Assert.Equal("主标题", text.StyleName);
        Assert.Equal("主标题", nested.StyleName);

        state.DuplicateReportStyle(style);
        ReportStyle copy = Assert.Single(state.Report.Styles, item => !ReferenceEquals(item, style));
        Assert.StartsWith("主标题 副本", copy.Name, StringComparison.Ordinal);
        Assert.Equal(style.FontSize, copy.FontSize);
        Assert.Equal(ReportBorderLines.All, copy.BorderLines);
        Assert.Equal("#336699", copy.BorderColor);
        Assert.Equal(2, copy.BorderWidth);
        Assert.False(copy.ApplyFill);
        state.RemoveReportStyle(style);
        Assert.Single(state.Report.Styles);
        Assert.Null(text.StyleName);
        Assert.Null(nested.StyleName);
        Assert.True(state.HasUnsavedChanges);
    }

    /// <summary>验证可以从当前组件最终外观创建样式，并清除所选组件的内联遮蔽项。</summary>
    [Fact]
    public void DesignerStateCreatesStyleFromSelectedComponent()
    {
        DesignerState state = new();
        state.AddText();
        TextObject text = Assert.IsType<TextObject>(state.SelectedComponent);
        text.FontFamily = "Microsoft YaHei";
        text.FontSize = 18;
        text.Foreground = "#123456";
        text.Background = "#eeeeee";
        text.Bold = true;
        text.BorderLines = ReportBorderLines.Left | ReportBorderLines.Bottom;
        text.BorderColor = "#336699";
        text.BorderWidth = 2;

        state.CreateReportStyleFromSelection();

        ReportStyle style = Assert.Single(state.Report.Styles);
        Assert.Equal("Microsoft YaHei", style.FontFamily);
        Assert.Equal(18, style.FontSize);
        Assert.Equal("#123456", style.Foreground);
        Assert.True(style.Bold);
        Assert.Equal(ReportBorderLines.Left | ReportBorderLines.Bottom, style.BorderLines);
        Assert.Equal("#336699", style.BorderColor);
        Assert.Equal(2, style.BorderWidth);
        Assert.Equal(style.Name, text.StyleName);
        Assert.Null(text.FontFamily);
        Assert.Null(text.Bold);
        Assert.Equal(ReportBorderLines.None, text.BorderLines);
    }

    /// <summary>验证重复连接名称、空提供程序和丢失连接引用会产生明确诊断。</summary>
    [Fact]
    public void ValidatorFindsDataConnectionProblems()
    {
        ReportDocument report = new()
        {
            DataConnections = [new ReportDataConnection { Name = "Main", Provider = string.Empty }, new ReportDataConnection { Name = "Main", Provider = "SQLiteDataConnection" }],
            DataSources = [new ReportDataSource { Name = "Orders", Kind = ReportDataSourceKind.Sql, ConnectionName = "Missing", Query = "select 1", Parameters = [new ReportDataParameter()] }],
            DataRelations = [new ReportDataRelation { Name = "Broken", ParentDataSourceName = "MissingParent", ChildDataSourceName = "Orders", ParentColumns = "Id,Code", ChildColumns = "OrderId" }],
            Pages = [new ReportPage()],
        };

        IReadOnlyList<ReportValidationIssue> issues = new ReportTemplateValidator().Validate(report);
        Assert.Contains(issues, issue => issue.Code == "CONNECTION_NAME_DUPLICATE");
        Assert.Contains(issues, issue => issue.Code == "CONNECTION_PROVIDER_EMPTY");
        Assert.Contains(issues, issue => issue.Code == "CONNECTION_MISSING");
        Assert.Contains(issues, issue => issue.Code == "RELATION_PARENT_MISSING");
        Assert.Contains(issues, issue => issue.Code == "RELATION_COLUMNS_INVALID");
        Assert.Contains(issues, issue => issue.Code == "DATA_PARAMETER_NAME_EMPTY");
    }
    /// <summary>验证 Matrix 条件样式的空名称和反向数值区间会被校验器定位。</summary>
    [Fact]
    public void ValidatorFindsInvalidMatrixCellStyleRules()
    {
        ReportDocument report = new()
        {
            Pages = [new ReportPage { Bands = [new ReportBand { Height = 20, Components = [new MatrixObject { Name = "Matrix1", Width = 80, Height = 15, RowExpression = "[Fields.Region]", ColumnExpression = "[Fields.Month]", CellStyleRules = [new MatrixCellStyleRule { Name = string.Empty, MinimumValue = 100, MaximumValue = 10 }] }] }] }],
        };

        IReadOnlyList<ReportValidationIssue> issues = new ReportTemplateValidator().Validate(report);

        Assert.Contains(issues, issue => issue.Code == "MATRIX_STYLE_NAME_EMPTY");
        Assert.Contains(issues, issue => issue.Code == "MATRIX_STYLE_RANGE_INVALID" && issue.Severity == ReportValidationSeverity.Error);
    }
    /// <summary>验证嵌套 DataBand 引用不存在的 Dictionary 关系时产生明确诊断。</summary>
    [Fact]
    public void ValidatorFindsMissingBandRelation()
    {
        ReportDocument report = new()
        {
            DataSources = [new ReportDataSource { Name = "Master" }, new ReportDataSource { Name = "Detail" }],
            Pages = [new ReportPage { Bands = [new ReportBand { Name = "MasterBand", Kind = ReportBandKind.Data, Height = 10, DataSourceName = "Master" }, new ReportBand { Name = "DetailBand", Kind = ReportBandKind.Data, Height = 10, DataSourceName = "Detail", ParentBandName = "MasterBand", RelationName = "Missing" }] }],
        };

        IReadOnlyList<ReportValidationIssue> issues = new ReportTemplateValidator().Validate(report);

        Assert.Contains(issues, issue => issue.Code == "BAND_RELATION_MISSING");
    }

    /// <summary>验证图表数值轴的反向范围和非正刻度会被校验器拒绝。</summary>
    [Fact]
    public void ValidatorFindsInvalidChartAxisSettings()
    {
        ReportDocument report = new()
        {
            Pages = [new ReportPage { Bands = [new ReportBand { Height = 20, Components = [new ChartObject { Name = "Chart1", Width = 80, Height = 15, ValueExpression = "[Fields.Amount]", ValueAxisMinimum = 20, ValueAxisMaximum = 10, ValueAxisMajorUnit = 0 }] }] }],
        };

        IReadOnlyList<ReportValidationIssue> issues = new ReportTemplateValidator().Validate(report);

        Assert.Contains(issues, issue => issue.Code == "CHART_AXIS_RANGE_INVALID" && issue.Severity == ReportValidationSeverity.Error);
        Assert.Contains(issues, issue => issue.Code == "CHART_AXIS_UNIT_INVALID" && issue.Severity == ReportValidationSeverity.Error);
    }

    /// <summary>验证嵌套组件参与名称、样式和直接父容器边界校验，并携带稳定定位标识。</summary>
    [Fact]
    public void ValidatorFindsNestedContainerProblems()
    {
        TextObject outOfContainer = new()
        {
            Name = "Duplicate",
            Left = 28,
            Top = 12,
            Width = 10,
            Height = 8,
            Text = "越界",
            StyleName = "MissingStyle",
        };
        ContainerObject container = new()
        {
            Name = "Container1",
            Width = 30,
            Height = 15,
            Components = [new TextObject { Name = "Duplicate", Width = 5, Height = 4, Text = "正常" }, outOfContainer],
        };
        ReportDocument report = new()
        {
            Pages = [new ReportPage { Bands = [new ReportBand { Name = "Data1", Height = 30, Components = [container] }] }],
        };

        IReadOnlyList<ReportValidationIssue> issues = new ReportTemplateValidator().Validate(report);

        ReportValidationIssue boundary = Assert.Single(issues.Where(issue => issue.Code == "COMPONENT_OUT_OF_CONTAINER"));
        Assert.Equal(outOfContainer.Id, boundary.ObjectId);
        Assert.Contains("Container1/组件/Duplicate", boundary.Path, StringComparison.Ordinal);
        Assert.Contains(issues, issue => issue.Code == "STYLE_MISSING" && issue.ObjectId == outOfContainer.Id);
        Assert.Equal(2, issues.Count(issue => issue.Code == "NAME_DUPLICATE"));
    }

    /// <summary>验证点击可定位校验问题会选中任意深度容器后代并同步所属页面和 Band。</summary>
    [Fact]
    public void DesignerStateCanNavigateToNestedValidationIssue()
    {
        DesignerState state = new();
        ReportBand band = state.Report.Pages[0].Bands.Single(item => item.Kind == ReportBandKind.Data);
        TextObject child = new() { Name = "Outside", Left = 18, Top = 8, Width = 10, Height = 8, Text = "越界" };
        ContainerObject container = new() { Name = "Container1", Left = 10, Top = 5, Width = 20, Height = 12, Components = [child] };
        band.Components.Add(container);

        state.ValidateReport();
        ReportValidationIssue issue = Assert.Single(state.ValidationIssues.Where(item => item.Code == "COMPONENT_OUT_OF_CONTAINER"));
        Assert.True(state.HasValidationIssue(child));

        state.SelectReport();
        state.SelectValidationIssue(issue);

        Assert.Same(child, state.SelectedComponent);
        Assert.Same(band, state.SelectedBand);
        Assert.Contains("COMPONENT_OUT_OF_CONTAINER", state.StatusMessage, StringComparison.Ordinal);
    }
}
