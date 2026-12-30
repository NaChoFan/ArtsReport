using ArtsReport.Designer.Abstractions;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>为模板问题提供简短、可直接执行的下一步。仅用稳定代码分类，不解释或回显运行数据。</summary>
internal static class DesignerValidationHelp
{
    /// <summary>插入校验列表和定位后的状态栏，保证用户滚动画布后仍能看到处理方法。</summary>
    /// <param name="issue">模板校验或表达式计算生成的问题。</param>
    /// <returns>当前问题的建议操作。</returns>
    internal static string For(ReportValidationIssue issue) => issue.Code switch
    {
        "FIELD_TEXT_OVERLAP" => "移动选中的字段框，或在属性中调整左边距和顶边距。需要叠放时可忽略。",
        "NAME_DUPLICATE" => "在属性中改为报表内唯一的名称，再检查引用它的表达式。",
        "PAGE_SIZE_INVALID" => "在页面设置中选择纸张，或将宽度与高度设为正数。",
        "BAND_HEIGHT_INVALID" => "调整报表带高度，使它容纳所有组件。",
        "BAND_COLUMNS_OVERFLOW" => "减少栏数或栏宽，也可将栏宽设为 0 自动均分。",
        "DATA_SOURCE_MISSING" => "在报表带属性中重新选择数据源，或在报表设置中补充缺失的表。",
        "PARENT_BAND_MISSING" => "在报表带属性中选择当前页面已有的主带。",
        "BAND_RELATION_MISSING" => "重新选择数据关系，或在报表设置中建立主从关系。",
        "COMPONENT_OUT_OF_CONTAINER" => "将组件移回父容器内，或增大容器尺寸。",
        "COMPONENT_OUT_OF_BOUNDS" => "检查组件位置和尺寸，使其不超出报表带和页边距。",
        "COMPONENT_SIZE_INVALID" => "调整组件宽高。若为直线，请分开两个端点。",
        "STYLE_MISSING" => "重新选择已有样式，或清空样式名称。",
        "REPORT_NO_PAGE" => "在文件菜单中新建报表页面。",
        "CONNECTION_MISSING" => "为此数据源选择已有连接，或先创建数据连接。",
        "EXPRESSION_FIELD_NOT_FOUND" or "EXPRESSION_FIELD_SOURCE_UNAVAILABLE" =>
            "核对所选数据源，从数据面板重新选取已启用的字段。",
        _ when issue.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal) =>
            "按下方路径核对表达式和参数，修改后按 F5 验证。",
        _ when issue.Code.StartsWith("RELATION_", StringComparison.Ordinal) =>
            "检查主从表名称及关联列，按相同顺序逐列配对。",
        _ when issue.Code.StartsWith("CONNECTION_", StringComparison.Ordinal) =>
            "在数据连接中核对连接名称、驱动和超时设置。",
        _ when issue.Code.StartsWith("DATA_PARAMETER_", StringComparison.Ordinal) =>
            "展开该数据源的查询参数，核对参数名称、类型、长度和方向。",
        "STYLE_NAME_DUPLICATE" => "为重复样式分别命名，再重新选择组件样式。",
        _ => "按下方路径调整对应属性，修改后再次校验。",
    };
}
