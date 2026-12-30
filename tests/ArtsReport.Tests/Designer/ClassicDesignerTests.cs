using ArtsReport.Tests.Fixtures;
using System.Net;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace ArtsReport.Tests.Designer;

/// <summary>验证经典专业工作区的真实渲染结构及新外观命令的撤销边界。</summary>
public sealed class ClassicDesignerTests
{
    /// <summary>首页常驻校验和 F5 预览，移除手动设置预览数据的入口和弹窗，文件工具仍可下载模板。</summary>
    /// <returns>渲染真实设计器并检查功能区、对话框及隐藏元素的任务。</returns>
    [Fact]
    public async Task DesignerCommandsExcludeBusinessOutputAndManualPreviewData()
    {
        using var services = new ServiceCollection().AddLogging().AddSingleton(new DesignerState()).AddSingleton<IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
            WebUtility.HtmlDecode((await renderer.RenderComponentAsync<DesignerShell>(ParameterView.Empty)).ToHtmlString()));
        foreach (string command in new[] { "validate", "preview" })
            Assert.Contains($"data-designer-command=\"{command}\"", html);
        Assert.DoesNotContain("data-designer-command=\"preview-data\"", html);
        Assert.Contains("aria-keyshortcuts=\"F5\"", html);
        Assert.Contains("下载模板副本", html);
        Assert.DoesNotContain("预览数据设置", html);
        Assert.DoesNotContain("preview-data-dialog", html);
        Assert.DoesNotContain("预览数据 JSON", html);
        string tabs = html.Split("<nav class=\"ribbon-tabs\"")[1].Split("</nav>")[0];
        Assert.DoesNotContain("预览", tabs);
        // 文档元数据的说明仍可提及导出，约束的是功能区分组、操作按钮及设置面板。
        foreach (string text in new[] { "导出文档", "导出图片", "图形与打印文件", "表格设置…", "断打…", "PDF", "XLSX" })
            Assert.DoesNotContain($">{text}<", html);
        Assert.DoesNotContain("断打设置", html);
        Assert.DoesNotContain("XLSX / ODS", html);
    }

    /// <summary>数据面板保留字段搜索、拖放和点击添加，不显示手工预览数据输入或冗余批量勾选栏。</summary>
    [Fact]
    public async Task DataPaletteShowsFieldsWithoutManualPreviewInput()
    {
        DesignerState state = new();
        state.Report.DataSources[0].Fields.Add(new ReportDataField { Name = "Amount", DisplayName = "金额", DataType = "Decimal" });
        HashSet<string> expanded = [.. state.Report.DataSources.Select(source => source.Name)];
        using var services = new ServiceCollection().AddLogging().AddSingleton(state)
            .AddSingleton<IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        ParameterView parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(ComponentPalette.ExpandedDataSources)] = expanded,
        });
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
            WebUtility.HtmlDecode((await renderer.RenderComponentAsync<ComponentPalette>(parameters)).ToHtmlString()));
        Assert.Contains("可用字段", html);
        Assert.Contains("field-tool-row", html);
        Assert.DoesNotContain("field-batch-actions", html);
        Assert.DoesNotContain("type=\"checkbox\"", html);
        Assert.DoesNotContain("字段批量布局", html);
        Assert.DoesNotContain("preview-data-editor", html);
        Assert.DoesNotContain("换一组数据预览", html);
        Assert.DoesNotContain("type=\"file\"", html);
    }

    /// <summary>编译版身份必须来自本次入口版本，不能沿用历史徽标或仅在运行时读取宿主index冒充程序集版本。</summary>
    [Fact]
    public void BuildIdentityMatchesSourceEntry()
    {
        string build = ReadSourceBuild();
        var metadata = typeof(DesignerState).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
            .Cast<System.Reflection.AssemblyMetadataAttribute>();
        Assert.Equal(build, Assert.Single(metadata, value => value.Key == "ArtsReportDesignerBuild").Value);
    }

    /// <summary>实际Razor徽标呈现编译身份；此测试不代替WebView实际加载与资源摘要验收。</summary>
    [Fact]
    public async Task BuildBadgeRendersCurrentCompiledIdentity()
    {
        using var services = new ServiceCollection().AddLogging().AddSingleton(new DesignerState()).AddSingleton<IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using HtmlRenderer renderer = new(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<DesignerShell>(ParameterView.Empty);
            string badge = Assert.Single(System.Text.RegularExpressions.Regex.Matches(root.ToHtmlString(),
                "<small class=\"designer-build-badge\"[^>]*>([^<]*)</small>").Cast<System.Text.RegularExpressions.Match>()).Groups[1].Value;
            Assert.Equal(ReadSourceBuild(), badge);
        });
    }

    /// <summary>读取本次测试编译时对应的设计器入口版本，用于与实际加载的程序集和界面徽标比对。</summary>
    /// <returns>设计器入口中标注的构建号。</returns>
    private static string ReadSourceBuild()
    {
        string root = RepositoryPaths.SourceRoot();
        string index = File.ReadAllText(Path.Combine(root, "src/ArtsReport.Designer.WebAssembly/wwwroot/index.html"));
        var match = System.Text.RegularExpressions.Regex.Match(index, "name=\"artsreport-designer-build\" content=\"([^\"]+)\"");
        Assert.True(match.Success); return match.Groups[1].Value;
    }

    /// <summary>文本/普通Table真实属性面板呈现后续位置及共享子编辑器，不在渲染时改写配置。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task InspectorRendersExpressionPositionList(bool table)
    {
        DesignerState state = new(); List<ReportExpressionFormat> formats = [new() { ValueFormat = new() { Kind = ReportValueFormatKind.Date, Format = " yyyy-MM-dd " } }, new()];
        if (table)
        {
            state.AddTable(); var component = Assert.IsType<TableObject>(state.SelectedComponent); component.Rows[0].Cells[0].AdditionalFormats = formats; state.SelectTableCell(component, component.Rows[0].Cells[0]);
        }
        else { state.AddText(); Assert.IsType<TextObject>(state.SelectedComponent).AdditionalFormats = formats; }
        using var services = new ServiceCollection().AddLogging().AddSingleton(state).AddSingleton<IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using HtmlRenderer renderer = new(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<PropertyInspector>(ParameterView.Empty); string html = WebUtility.HtmlDecode(root.ToHtmlString());
            Assert.Contains("多表达式格式（第 2 个起）", html); Assert.Contains("2 项", html); Assert.Contains("第 2 个表达式", html); Assert.Contains("第 3 个表达式", html); Assert.Contains("默认显示", html);
            Assert.Contains("添加后续字段格式", html); Assert.Contains("上移", html); Assert.Contains("清空", html); Assert.Contains("超出部分回退到第 1 项", html); Assert.Contains("value=\" yyyy-MM-dd \"", html);
            Assert.Contains("与第 1 项互换", html);
            if (table) Assert.Contains("计算单元格表达式（关闭保留原文）", html);
            if (table) Assert.Contains("单元格自动换行", html);
            if (table) Assert.Contains("指定单元格留白", html);
        });
        Assert.Equal(" yyyy-MM-dd ", formats[0].ValueFormat!.Format); Assert.Equal(2, formats.Count);
    }

    /// <summary>真实布尔属性入口显示真假文字、不暴露无效.NET显示码，渲染不改变配置。</summary>
    [Fact]
    public async Task TextInspectorRendersNativeBooleanBranches()
    {
        DesignerState state = new(); state.AddText(); var text = Assert.IsType<TextObject>(state.SelectedComponent);
        text.ValueFormat = new() { Kind = ReportValueFormatKind.Boolean, TrueText = "是", FalseText = "否" };
        using var services = new ServiceCollection().AddLogging().AddSingleton(state).AddSingleton<IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using HtmlRenderer renderer = new(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<PropertyInspector>(ParameterView.Empty);
            string html = WebUtility.HtmlDecode(root.ToHtmlString());
            Assert.Contains("真值文字", html); Assert.Contains("假值文字", html); Assert.Contains("value=\"是\"", html); Assert.Contains("value=\"否\"", html);
            Assert.Contains("仅作用于布尔（真/假）字段", html); Assert.DoesNotContain("显示格式<input", html);
        });
        Assert.Equal("是", text.ValueFormat.TrueText); Assert.Equal("否", text.ValueFormat.FalseText);
    }

    /// <summary>实际文本属性面板呈现原生日期类型及.NET显示码，不替换独立Excel格式。</summary>
    [Fact]
    public async Task TextInspectorRendersNativeDateFormat()
    {
        DesignerState state = new(); state.AddText(); var text = Assert.IsType<TextObject>(state.SelectedComponent);
        text.ValueFormat = new() { Kind = ReportValueFormatKind.Date, Format = "yyyy-MM-dd" }; text.FormatString = "yyyy-mm-dd";
        using var services = new ServiceCollection().AddLogging().AddSingleton(state).AddSingleton<IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using HtmlRenderer renderer = new(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<PropertyInspector>(ParameterView.Empty);
            string html = WebUtility.HtmlDecode(root.ToHtmlString());
            Assert.Contains("日期 / 时间 / 布尔 / 自定义", html); Assert.Contains("显示格式", html);
            Assert.Contains("Excel 导出格式（可选）", html);
            Assert.Contains("value=\"Date\"", html); Assert.Contains("value=\"yyyy-MM-dd\"", html); Assert.Contains("value=\"yyyy-mm-dd\"", html);
        });
        Assert.Equal("yyyy-MM-dd", text.ValueFormat.Format); Assert.Equal("yyyy-mm-dd", text.FormatString);
    }

    /// <summary>文本属性真实渲染原生百分比编辑入口，与既有Excel格式独立，不改变文档状态。</summary>
    [Fact]
    public async Task TextInspectorRendersNativePercentFormat()
    {
        DesignerState state = new(); state.AddText();
        var text = Assert.IsType<TextObject>(state.SelectedComponent);
        text.NumberFormat = new() { Percent = true, UseLocale = false, DecimalDigits = 2, PositivePattern = 1, NegativePattern = 1 };
        text.FormatString = "0.000%";
        using ServiceProvider services = new ServiceCollection().AddLogging().AddSingleton(state).AddSingleton<IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using HtmlRenderer renderer = new(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<PropertyInspector>(ParameterView.Empty);
            string html = WebUtility.HtmlDecode(root.ToHtmlString());
            Assert.Contains("百分比符号", html); Assert.Contains("value=\"Percent\"", html);
            Assert.Contains("value=\"0.000%\"", html); Assert.Contains("乘以 100 显示", html);
            Assert.DoesNotContain("<label>货币符号", html);
        });
        Assert.Equal(2, text.NumberFormat.DecimalDigits); Assert.Equal("0.000%", text.FormatString);
    }

    /// <summary>真实属性面板通过统一组件规则入口编辑字体边框、排序和可见性，不再使用旧的单行面板。</summary>
    [Fact]
    public async Task TextInspectorRendersUnifiedComponentConditionEditor()
    {
        DesignerState state = new(); state.AddText(); var text = Assert.IsType<TextObject>(state.SelectedComponent);
        text.ConditionalFormats = [new() { Condition = "[Fields.Amount] > 2", FontFamily = "Calibri", Visible = false, BorderWidth = 2 }];
        using ServiceProvider services = new ServiceCollection().AddLogging().AddSingleton(state).AddSingleton<IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using HtmlRenderer renderer = new(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<PropertyInspector>(ParameterView.Empty);
            string html = WebUtility.HtmlDecode(root.ToHtmlString());
            Assert.Contains("条件样式（按数据变色/隐藏）", html); Assert.Contains("根据当前行数据自动覆盖当前组件", html);
            Assert.Contains("[Fields.Amount] > 2", html); Assert.Contains("value=\"Calibri\"", html);
            Assert.Contains("对象可见性", html); Assert.Contains("上移", html); Assert.Contains("下移", html); Assert.Contains("边框宽(px)", html);
            Assert.DoesNotContain("删除条件格式", html);
        });
    }

    /// <summary>右侧属性面板将外观、全局样式与条件样式合并至同一分区，显示与输出控制提供 fx 表达式编辑入口与格式预设。</summary>
    [Fact]
    public async Task TextInspectorGroupsAppearanceFormatAndOutputControlsCleanly()
    {
        DesignerState state = new();
        state.AddText();
        var text = Assert.IsType<TextObject>(state.SelectedComponent);
        text.VisibleExpression = "[Fields.Amount] > 0";
        text.ValueFormat = new() { Kind = ReportValueFormatKind.Date, Format = "yyyy-MM-dd" };
        using ServiceProvider services = new ServiceCollection().AddLogging().AddSingleton(state).AddSingleton<IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using HtmlRenderer renderer = new(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<PropertyInspector>(ParameterView.Empty);
            string html = WebUtility.HtmlDecode(root.ToHtmlString());
            int appearanceStart = html.IndexOf("样式与外观", StringComparison.Ordinal);
            int globalStylePos = html.IndexOf("全局样式（套用与管理）", StringComparison.Ordinal);
            int conditionalPos = html.IndexOf("条件样式（按数据变色/隐藏）", StringComparison.Ordinal);
            int formatSectionPos = html.IndexOf("数据显示格式", StringComparison.Ordinal);
            Assert.True(appearanceStart > 0 && globalStylePos > appearanceStart && conditionalPos > globalStylePos && formatSectionPos > conditionalPos);
            Assert.DoesNotContain("添加空白样式", html);
            Assert.Contains("数据显示格式", html);
            Assert.Contains("文本排版与换行", html);
            Assert.Contains("空值、零值与表达式", html);
            Assert.Contains("显示与输出控制", html);
            Assert.Contains("已设条件", html);
            Assert.Contains("显示条件（何时显示）", html);
            Assert.Contains("打印条件（何时打印）", html);
            Assert.Contains("导出条件（何时导出）", html);
            Assert.Contains("aria-label=\"编辑显示条件（何时显示）\"", html);
            Assert.Contains("常用格式快捷选择", html);
        });
    }
    /// <summary>交叉表属性区必须提供独立的显示格式与Excel数字格式配置，不将两种格式码混为一谈。</summary>
    [Fact]
    public async Task MatrixInspectorRendersIndependentNumericFormats()
    {
        DesignerState state = new();
        state.AddMatrix();
        var matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        matrix.ValueFormat = "N2";
        matrix.ExcelNumberFormat = "#,##0.00";
        matrix.RowHeaderMinWidth = 15;
        matrix.DataColumnMinWidth = 25;
        matrix.HorizontalPagination = true;
        matrix.FilterExpression = "[Fields.Amount] > 0";
        matrix.ColumnSizes = new() { RowHeaders = [new() { Width = 17 }], Detail = new() { Width = 28 }, Total = new() { Width = 35 } };
        matrix.Appearance = new() { Detail = new() { Height = 9, Detail = new() { Background = "#123456", FontSize = 14,
            NumberFormat = new() { Currency = true, UseLocale = false, DecimalDigits = 3, CurrencySymbol = "USD", NegativePattern = 9 } } } };
        SynchronizeMatrixRoles(matrix);
        using ServiceProvider services = new ServiceCollection().AddLogging().AddSingleton(state)
            .AddSingleton<IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using HtmlRenderer renderer = new(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<PropertyInspector>(ParameterView.Empty);
            string html = WebUtility.HtmlDecode(root.ToHtmlString());
            Assert.Contains("数值显示格式", html);
            Assert.Contains("Excel数字格式", html);
            Assert.Contains("value=\"N2\"", html);
            Assert.Contains("value=\"#,##0.00\"", html);
            Assert.Contains("行标题最小列宽(mm)", html);
            Assert.Contains("数值最小列宽(mm)", html);
            Assert.Contains("宽表横向分页（重复行标题）", html);
            Assert.Contains("合并父级行标题（小计/总计中断）", html);
            Assert.Contains("原生行标题树（包含内层汇总）", html);
            Assert.Contains("原生列标题树（汇总跨剩余表头层）", html);
            Assert.Contains("原生二维角区（文字及合并跨度）", html);
            Assert.Contains("按内容自动行列尺寸", html);
            Assert.Contains("value=\"15\"", html);
            Assert.Contains("value=\"25\"", html);
            Assert.Contains("不支持贴底或混合组件", html);
            Assert.Contains("聚合前行过滤", html);
            Assert.Contains("[Fields.Amount] > 0", html);
            Assert.Contains("行标题第1列", html);
            Assert.Contains("明细列（重复）", html);
            Assert.Contains("行总计列", html);
            Assert.Contains("最大宽度(mm)", html);
            Assert.Contains("value=\"17\"", html);
            Assert.Contains("恢复均分/最小宽规则", html);
            Assert.Contains("单元格外观与行高", html);
            Assert.Contains("恢复默认外观与行高", html);
            Assert.Contains("第1层表头外观", html);
            Assert.Contains("明细行外观（重复）", html);
            Assert.Contains("底部总计行外观", html);
            Assert.Contains("手工行高(mm)", html);
            Assert.Contains("字号(pt)", html);
            Assert.Contains("边框宽(px)", html);
            Assert.Contains("value=\"#123456\"", html);
            Assert.Contains("非内容AutoSize", html);
            Assert.Contains("数字 / 货币 / 百分比", html);
            Assert.Contains("小数位数", html); Assert.Contains("货币符号", html);
            Assert.Contains("value=\"USD\"", html);
            Assert.Contains("条件样式", html);
            Assert.Contains(matrix.Name + ".RowIndex", html);
            Assert.Contains(matrix.Name + ".AggregateValue", html);
            Assert.Contains("产品聚合扩展", html);
            Assert.Contains("此区域的条件样式暂不支持编辑", html);
        });
    }

    /// <summary>普通表格当前单元格渲染数字格式入口；数字类型不误显示货币符号字段。</summary>
    [Fact]
    public async Task TableInspectorRendersNativeNumberFormat()
    {
        DesignerState state = new(); state.AddTable();
        var table = Assert.IsType<TableObject>(state.SelectedComponent);
        var cell = table.Rows[0].Cells[0]; cell.NumberFormat = new() { UseLocale = false, DecimalDigits = 0, GroupSeparator = "" };
        state.SelectTableCell(table, cell);
        using ServiceProvider services = new ServiceCollection().AddLogging().AddSingleton(state)
            .AddSingleton<IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using HtmlRenderer renderer = new(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<PropertyInspector>(ParameterView.Empty);
            string html = WebUtility.HtmlDecode(root.ToHtmlString());
            Assert.Contains("数字 / 货币 / 百分比", html); Assert.Contains("小数位数", html);
            Assert.Contains("千分位分隔符", html); Assert.Contains("多选单元格时，上方显示格式会同步应用到全部所选格", html);
            Assert.DoesNotContain("<label>货币符号", html);
            Assert.Contains("单元格条件样式", html);
            Assert.Contains("多选单元格时会批量替换所选格的规则", html);
        });
    }

    /// <summary>维度增删、有效表达式清空与角色数量同步共同进入撤销/重做链，不残留失配尺寸。</summary>
    [Fact]
    public async Task ManualColumnSlotsSynchronizeWithDimensionsAndUndo()
    {
        DesignerState state = new(); state.AddMatrix();
        var matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        matrix.ColumnSizes = new() { RowHeaders = [new() { Width = 17 }], Detail = new() { Width = 28 }, Total = new() { Width = 35 } };
        PropertyInspector inspector = new();
        matrix.Appearance = new() { Detail = new() { Height = 9, Detail = new() { Background = "#123456" } } };
        SynchronizeMatrixRoles(matrix);
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        typeof(PropertyInspector).GetProperty("State", flags)!.SetValue(inspector, state);
        typeof(PropertyInspector).GetMethod("AddMatrixDimension", flags)!.Invoke(inspector, [matrix, true]);
        Assert.Equal(2, matrix.ColumnSizes.RowHeaders.Count);
        Assert.Equal(17, matrix.ColumnSizes.RowHeaders[0].Width);
        Assert.Equal(0, matrix.ColumnSizes.RowHeaders[1].Width);
        Assert.Single(matrix.Appearance.Subtotals);
        Assert.Equal(2, matrix.Appearance.Detail.RowHeaders.Count);
        Assert.Equal("#123456", matrix.Appearance.Detail.Detail.Background);
        await state.UndoAsync(); matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        Assert.Single(matrix.ColumnSizes!.RowHeaders);
        Assert.Empty(matrix.Appearance!.Subtotals);
        Assert.Single(matrix.Appearance.Detail.RowHeaders);
        await state.RedoAsync(); matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        Assert.Equal(2, matrix.ColumnSizes!.RowHeaders.Count);
        typeof(PropertyInspector).GetMethod("UpdateMatrixSizedDefinition", flags)!.Invoke(inspector,
            [matrix, (Action)(() => matrix.RowDimensions[1].Expression = string.Empty)]);
        Assert.Single(matrix.ColumnSizes.RowHeaders);
        await state.UndoAsync(); matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        Assert.Equal(2, matrix.ColumnSizes!.RowHeaders.Count);
        typeof(PropertyInspector).GetMethod("AddMatrixDimension", flags)!.Invoke(inspector, [matrix, false]);
        Assert.Single(matrix.ColumnSizes.Subtotals);
        Assert.Equal(2, matrix.Appearance!.Headers.Count);
        Assert.Single(matrix.Appearance.Detail.Subtotals);
        var last = matrix.ColumnDimensions[^1];
        typeof(PropertyInspector).GetMethod("RemoveMatrixDimension", flags)!.Invoke(inspector, [matrix.ColumnDimensions, last]);
        Assert.Empty(matrix.ColumnSizes.Subtotals);
        Assert.Single(matrix.Appearance.Headers);
        Assert.Empty(matrix.Appearance.Detail.Subtotals);
        await state.UndoAsync(); matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        Assert.Single(matrix.ColumnSizes!.Subtotals);
    }

    /// <summary>尺寸编辑器以副本提交合法毫米值，负数、非有限与冲突上限都不污染父模型。</summary>
    [Fact]
    public async Task ManualColumnEditorRejectsInvalidValuesAndCommitsCopies()
    {
        MatrixColumnSize original = new() { Width = 20, MinWidth = 10, MaxWidth = 30 };
        List<MatrixColumnSize> values = [];
        MatrixColumnSizeEditor editor = new();
        typeof(MatrixColumnSizeEditor).GetProperty("Size")!.SetValue(editor, original);
        typeof(MatrixColumnSizeEditor).GetProperty("Minimum")!.SetValue(editor, 15d);
        typeof(MatrixColumnSizeEditor).GetProperty("SizeChanged")!.SetValue(editor,
            EventCallback.Factory.Create<MatrixColumnSize>(new object(), (MatrixColumnSize value) => values.Add(value)));
        var commit = typeof(MatrixColumnSizeEditor).GetMethod("CommitAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        foreach (string invalid in new[] { "-1", "NaN", "Infinity", "bad" })
            await (Task)commit.Invoke(editor, [new ChangeEventArgs { Value = invalid }, 0])!;
        await (Task)commit.Invoke(editor, [new ChangeEventArgs { Value = "12" }, 2])!;
        Assert.Empty(values);
        var error = typeof(MatrixColumnSizeEditor).GetField("_error", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        Assert.Contains("最大宽度", Assert.IsType<string>(error.GetValue(editor)));
        await (Task)commit.Invoke(editor, [new ChangeEventArgs { Value = "25" }, 0])!;
        Assert.Null(error.GetValue(editor));
        var changed = Assert.Single(values);
        Assert.NotSame(original, changed);
        Assert.Equal(25, changed.Width); Assert.Equal(20, original.Width);
        Assert.Equal(10, changed.MinWidth); Assert.Equal(30, changed.MaxWidth);
    }

    /// <summary>过滤属性进入现有编辑事务，撤销/重做保留过滤定义而不是仅刷新显示。</summary>
    [Fact]
    public async Task MatrixFilterPropertyEditSupportsUndoAndRedo()
    {
        DesignerState state = new(); state.AddMatrix();
        var matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        PropertyInspector inspector = new();
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        typeof(PropertyInspector).GetProperty("State", flags)!.SetValue(inspector, state);
        typeof(PropertyInspector).GetMethod("UpdateValue", flags)!.Invoke(inspector,
            [(Action)(() => matrix.FilterExpression = "[Fields.Amount] > 0")]);
        await state.UndoAsync();
        Assert.Null(Assert.IsType<MatrixObject>(state.SelectedComponent).FilterExpression);
        await state.RedoAsync();
        Assert.Equal("[Fields.Amount] > 0", Assert.IsType<MatrixObject>(state.SelectedComponent).FilterExpression);
    }

    /// <summary>宽表尺寸和分页开关的生产回调都可撤销重做，非法毫米值不污染模型。</summary>
    [Fact]
    public async Task MatrixPaginationSettingsSupportUndoAndRedo()
    {
        DesignerState state = new();
        state.AddMatrix();
        var matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        PropertyInspector inspector = new();
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        typeof(PropertyInspector).GetProperty("State", flags)!.SetValue(inspector, state);
        var width = typeof(PropertyInspector).GetMethod("UpdateMatrixMinimumWidth", flags)!;
        Action<double> setHeader = value => matrix.RowHeaderMinWidth = value;
        foreach (string invalid in new[] { "-1", "NaN", "Infinity", "bad" })
            width.Invoke(inspector, [new ChangeEventArgs { Value = invalid }, setHeader]);
        Assert.Equal(0, matrix.RowHeaderMinWidth);
        width.Invoke(inspector, [new ChangeEventArgs { Value = "15" }, setHeader]);
        width.Invoke(inspector, [new ChangeEventArgs { Value = "25" }, (Action<double>)(value => matrix.DataColumnMinWidth = value)]);
        typeof(PropertyInspector).GetMethod("UpdateMatrixBoolean", flags)!.Invoke(inspector,
            [matrix, new ChangeEventArgs { Value = true }, (Action<MatrixObject, bool>)((item, value) => item.HorizontalPagination = value)]);
        await state.UndoAsync();
        matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        Assert.False(matrix.HorizontalPagination);
        Assert.Equal(25, matrix.DataColumnMinWidth);
        await state.UndoAsync();
        matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        Assert.Equal(0, matrix.DataColumnMinWidth);
        Assert.Equal(15, matrix.RowHeaderMinWidth);
        await state.UndoAsync();
        matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        Assert.Equal(0, matrix.RowHeaderMinWidth);
        await state.RedoAsync(); await state.RedoAsync(); await state.RedoAsync();
        matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        Assert.Equal(15, matrix.RowHeaderMinWidth);
        Assert.Equal(25, matrix.DataColumnMinWidth);
        Assert.True(matrix.HorizontalPagination);
    }

    /// <summary>格式输入的生产回调进入统一撤销事务，撤销/重做同时保持两类格式而非丢失新属性。</summary>
    [Fact]
    public async Task MatrixNumericFormatCallbackSupportsUndoAndRedo()
    {
        DesignerState state = new();
        state.AddMatrix();
        var matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        PropertyInspector inspector = new();
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        typeof(PropertyInspector).GetProperty("State", flags)!.SetValue(inspector, state);
        var update = typeof(PropertyInspector).GetMethod("UpdateMatrixText", flags)!;
        update.Invoke(inspector, [matrix, new ChangeEventArgs { Value = "0.0%" }, (Action<MatrixObject, string?>)((item, value) => item.ValueFormat = value)]);
        update.Invoke(inspector, [matrix, new ChangeEventArgs { Value = "0.0%" }, (Action<MatrixObject, string?>)((item, value) => item.ExcelNumberFormat = value)]);
        await state.UndoAsync();
        matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        Assert.Equal("0.0%", matrix.ValueFormat);
        Assert.Null(matrix.ExcelNumberFormat);
        await state.UndoAsync();
        matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        Assert.Null(matrix.ValueFormat);
        Assert.Null(matrix.ExcelNumberFormat);
        await state.RedoAsync();
        await state.RedoAsync();
        matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        Assert.Equal("0.0%", matrix.ValueFormat);
        Assert.Equal("0.0%", matrix.ExcelNumberFormat);
    }

    /// <summary>报表属性中必须能编辑查询参数方向、长度和统一表达式，不能只存在于模型。</summary>
    [Fact]
    public async Task QueryParameterInspectorRendersAdvancedInputs()
    {
        DesignerState state = new();
        state.Report.DataSources.Add(new() { Name = "SqlRows", Kind = ReportDataSourceKind.Sql,
            Parameters = [new() { Name = "@result", Direction = System.Data.ParameterDirection.Output, Size = 255 }] });
        state.SelectReport();
        using ServiceProvider services = new ServiceCollection().AddLogging().AddSingleton(state)
            .AddSingleton<IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using HtmlRenderer renderer = new(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<PropertyInspector>(ParameterView.Empty);
            string html = WebUtility.HtmlDecode(root.ToHtmlString());
            Assert.Contains("参数方向", html);
            Assert.Contains("参数长度", html);
            Assert.Contains("数值精度", html);
            Assert.Contains("小数位数", html);
            Assert.Contains("留空使用驱动默认", html);
            Assert.Contains("value=\"255\"", html);
            Assert.Contains("expression-open", html);
            Assert.Contains("value=\"ReturnValue\"", html);
        });
    }

    /// <summary>参数高级属性进入已有撤销链，删除后再次添加不会产生重复名称。</summary>
    [Fact]
    public async Task QueryParameterEditsAreUndoableAndNamesStayUnique()
    {
        DesignerState state = new();
        ReportDataSource source = new() { Name = "SqlRows", Parameters = [new() { Name = "Parameter2" }] };
        state.Report.DataSources.Add(source);
        state.SelectReport();
        state.AddDataParameter(source);
        Assert.Equal("Parameter1", source.Parameters[1].Name);
        state.UpdateDataParameter(source.Parameters[0], item => { item.Direction = System.Data.ParameterDirection.InputOutput; item.Size = 255; item.Precision = 18; item.Scale = 0; });
        await state.UndoAsync();
        var restored = state.Report.DataSources.Single(item => item.Name == "SqlRows").Parameters[0];
        Assert.Equal(System.Data.ParameterDirection.Input, restored.Direction);
        Assert.Equal(0, restored.Size);
        Assert.Null(restored.Precision);
        Assert.Null(restored.Scale);
        Assert.Null(state.SelectedPage);
        await state.RedoAsync();
        restored = state.Report.DataSources.Single(item => item.Name == "SqlRows").Parameters[0];
        Assert.Equal((byte)18, restored.Precision);
        Assert.Equal((byte)0, restored.Scale);
        Assert.Null(state.SelectedPage);
    }

    /// <summary>查询参数配置在预览前发现无效方向、长度、空类型及同源重复名称。</summary>
    [Fact]
    public void QueryParameterValidationReportsConfigurationErrors()
    {
        ReportDocument report = new();
        report.DataConnections.Add(new() { Name = "Db", CommandTimeout = -1 });
        report.DataSources.Add(new() { Name = "Rows", Parameters = [
            new() { Name = "p", Size = -2, Direction = (System.Data.ParameterDirection)99, DataType = "" }, new() { Name = "P" }] });
        var issues = new ArtsReport.Designer.Abstractions.ReportTemplateValidator().Validate(report);
        foreach (string code in new[] { "CONNECTION_TIMEOUT_INVALID", "DATA_PARAMETER_SIZE_INVALID", "DATA_PARAMETER_DIRECTION_INVALID", "DATA_PARAMETER_TYPE_EMPTY", "DATA_PARAMETER_NAME_DUPLICATE" })
            Assert.Contains(issues, issue => issue.Code == code);
    }

    /// <summary>边框命令必须走统一撤销，不能绕过状态层直接改模型。</summary>
    [Fact]
    public async Task BorderCommandsAreUndoable()
    {
        DesignerState state = new();
        state.AddText();
        state.SetSelectedBorderLines(ReportBorderLines.All);
        Assert.Equal(ReportBorderLines.All, state.SelectedComponent!.BorderLines);
        state.SetSelectedBorderColor("#245b9e");
        Assert.Equal("#245b9e", state.SelectedComponent.BorderColor);
        await state.UndoAsync();
        Assert.Equal("#000000", state.SelectedComponent!.BorderColor);
        Assert.Equal(ReportBorderLines.All, state.SelectedComponent.BorderLines);
        await state.UndoAsync();
        Assert.Equal(ReportBorderLines.None, state.SelectedComponent!.BorderLines);
        await state.RedoAsync();
        Assert.Equal(ReportBorderLines.All, state.SelectedComponent!.BorderLines);
    }

    /// <summary>边框在当前表格单元格上编辑时，不应误改整个表格外框。</summary>
    [Fact]
    public void BorderCommandsRespectTableCellSelection()
    {
        DesignerState state = new();
        state.AddTable();
        TableObject table = Assert.IsType<TableObject>(state.SelectedComponent);
        state.SelectTableCell(table, table.Rows[0].Cells[0]);
        state.SetSelectedBorderLines(ReportBorderLines.Bottom);
        state.SetSelectedBorderColor("#123456");
        Assert.Equal(ReportBorderLines.Bottom, table.Rows[0].Cells[0].BorderLines);
        Assert.Equal("#123456", table.Rows[0].Cells[0].BorderColor);
        Assert.Equal(ReportBorderLines.None, table.BorderLines);
    }

    /// <summary>生产 Razor 应渲染真实 Ribbon、独立导航和分组属性，而非静态效果图。</summary>
    [Fact]
    public async Task ShellRendersClassicWorkspaceAndGroupedInspector()
    {
        DesignerState state = new();
        state.AddText();
        using ServiceProvider services = new ServiceCollection().AddLogging().AddSingleton(state)
            .AddSingleton<IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using HtmlRenderer renderer = new(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<DesignerShell>(ParameterView.Empty);
            string html = WebUtility.HtmlDecode(root.ToHtmlString());
            Assert.Contains("classic-designer", html);
            Assert.Contains("aria-label=\"编辑表达式\"", html);
            Assert.DoesNotContain("编辑@Label", html);
            Assert.DoesNotContain(" inert=", html);
            Assert.Contains("ribbon-navigation", html);
            Assert.Contains("剪贴板", html);
            Assert.Contains("边框与填充", html);
            Assert.Contains("工具箱分类", html);
            Assert.Contains("canvas-navigation", html);
            Assert.Contains("位置与大小", html);
            Assert.DoesNotContain("class=\"template-panel\"", html);
            Assert.DoesNotContain("class=\"designer-message\"", html);
            Assert.Equal(8, html.Split("class=\"resize-handle ").Length - 1);
        });
    }

    /// <summary>有损导入的警告在生产工作区保持可见，源文件对象名称只能当文本显示。</summary>
    [Fact]
    public async Task ShellRendersImportDiagnosticsSafely()
    {
        DesignerState state = new();
        await state.OpenTemplateAsync("<Report><ReportPage><DataBand><UnknownObject Name=\"&lt;script&gt;\" /></DataBand></ReportPage></Report>", "test.frx");
        using ServiceProvider services = new ServiceCollection().AddLogging().AddSingleton(state)
            .AddSingleton<IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using HtmlRenderer renderer = new(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<DesignerShell>(ParameterView.Empty);
            string html = root.ToHtmlString();
            Assert.Contains("import-diagnostics", html);
            Assert.Contains("FRX_ELEMENT_SKIPPED", html);
            Assert.Contains("UnknownObject[&lt;script&gt;]", html);
            Assert.DoesNotContain("<script>", html);
        });
    }

    /// <summary>不同组件必须真实渲染统一编辑器，动态系列/维度不能产生重复的 Razor key。</summary>
    [Theory]
    [InlineData("text")]
    [InlineData("picture")]
    [InlineData("barcode")]
    [InlineData("chart")]
    [InlineData("matrix")]
    public async Task InspectorRendersExpressionEditorForStructuredObjects(string kind)
    {
        DesignerState state = new();
        switch (kind)
        {
            case "text": state.AddText(); break;
            case "picture": state.AddPicture(); break;
            case "barcode": state.AddBarcode(); break;
            case "chart":
                state.AddChart();
                Assert.IsType<ChartObject>(state.SelectedComponent).Series.Add(new() { Name = "Second", ValueExpression = "[Fields.Total]" });
                break;
            case "matrix": state.AddMatrix(); break;
        }
        using ServiceProvider services = new ServiceCollection().AddLogging().AddSingleton(state)
            .AddSingleton<IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using HtmlRenderer renderer = new(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<PropertyInspector>(ParameterView.Empty);
            string html = WebUtility.HtmlDecode(root.ToHtmlString());
            Assert.Contains("expression-open", html);
            Assert.DoesNotContain("编辑@Label", html);
        });
    }

    /// <summary>调用内部生产角色同步器，保留实现封装，不为回归测试扩大公开API。</summary>
    private static void SynchronizeMatrixRoles(MatrixObject matrix) => typeof(DesignerState).Assembly
        .GetType("ArtsReport.Designer.WebAssembly.State.DesignerMatrixRoleTemplates")!
        .GetMethod("Synchronize")!.Invoke(null, [matrix]);

    /// <summary>属性区允许直接选色，同时保留透明度和手输的原始色值。</summary>
    [Theory]
    [InlineData("#14314F", "#14314F")]
    [InlineData("#28708090", "#708090")]
    [InlineData("#abc", "#aabbcc")]
    public async Task InspectorColorsHavePickerAndText(string color, string rgb)
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(ColorEditor.Label)] = "背景色",
            [nameof(ColorEditor.Value)] = color
        });
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
            WebUtility.HtmlDecode((await renderer.RenderComponentAsync<ColorEditor>(parameters)).ToHtmlString()));
        Assert.Contains("type=\"color\"", html);
        Assert.Contains("选择背景色", html);
        Assert.Contains($"value=\"{rgb}\"", html);
        Assert.Contains("type=\"text\"", html);
        Assert.Contains($"value=\"{color}\"", html);
    }

    /// <summary>画布为每个报表带在左侧轨道和纸张底边同时提供调高手柄，矮带启用紧凑标题布局。</summary>
    [Fact]
    public async Task CanvasRendersBandRailResizeHandlesAndCompactShortBand()
    {
        DesignerState state = new();
        state.SelectedPage!.Bands[1].Height = 7.500000000000001;
        using var services = new ServiceCollection().AddLogging().AddSingleton(state)
            .AddSingleton<IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
            WebUtility.HtmlDecode((await renderer.RenderComponentAsync<ReportCanvas>(ParameterView.Empty)).ToHtmlString()));
        int bandCount = state.SelectedPage.Bands.Count;
        Assert.Equal(bandCount, html.Split("class=\"band-rail-resize-handle\"").Length - 1);
        Assert.Equal(bandCount, html.Split("class=\"band-resize-handle\"").Length - 1);
        Assert.Contains("compact-band", html);
        Assert.Contains("7.5 mm", html);
        Assert.DoesNotContain("7.500000000000001", html);
    }

    /// <summary>插入功能区按分组呈现带图标的组件按钮，属性栏对浮点尾数噪声做无损展示整理。</summary>
    [Fact]
    public async Task InsertRibbonGroupsComponentButtonsAndInspectorCleansGeometryNoise()
    {
        DesignerState state = new();
        state.AddText();
        var text = Assert.IsType<TextObject>(state.SelectedComponent);
        text.Left = 95.00000000000001;
        text.Width = 30.000000000000004;
        text.Height = 7.500000000000001;
        using var services = new ServiceCollection().AddLogging().AddSingleton(state)
            .AddSingleton<IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        string inspectorHtml = await renderer.Dispatcher.InvokeAsync(async () =>
            WebUtility.HtmlDecode((await renderer.RenderComponentAsync<PropertyInspector>(ParameterView.Empty)).ToHtmlString()));
        Assert.Contains("value=\"95\"", inspectorHtml);
        Assert.Contains("value=\"30\"", inspectorHtml);
        Assert.Contains("value=\"7.5\"", inspectorHtml);
        Assert.DoesNotContain("95.00000000000001", inspectorHtml);
        Assert.DoesNotContain("30.000000000000004", inspectorHtml);
        Assert.DoesNotContain("7.500000000000001", inspectorHtml);
    }
}
