namespace Demo.Examples.Catalog;

/// <summary>
/// 提供示例分类的中文名称与简短职责说明，确保所有演示宿主展示一致的分类文案。
/// </summary>
public static class ExampleCategoryInfo
{
    /// <summary>
    /// 获取指定分类的中文标题。
    /// </summary>
    /// <param name="category">示例分类枚举值。</param>
    /// <returns>适合在导航栏、徽章与文档标题中展示的中文名称。</returns>
    public static string GetDisplayName(ExampleCategory category)
    {
        return category switch
        {
            ExampleCategory.DesktopUi => "桌面窗口与设计器",
            ExampleCategory.WebHost => "Web 核心与设计器",
            ExampleCategory.Templates => "模板读写与转换",
            ExampleCategory.Data => "数据绑定与查询",
            ExampleCategory.Components => "报表组件",
            ExampleCategory.Layout => "排版、分页与断打",
            ExampleCategory.Scripting => "脚本与表达式诊断",
            ExampleCategory.Export => "导出与安全选项",
            ExampleCategory.Delivery => "打印演练与传输",
            _ => category.ToString()
        };
    }

    /// <summary>
    /// 获取指定分类的用途说明。
    /// </summary>
    /// <param name="category">示例分类枚举值。</param>
    /// <returns>简短说明该分类下示例覆盖的业务能力。</returns>
    public static string GetDescription(ExampleCategory category)
    {
        return category switch
        {
            ExampleCategory.DesktopUi => "直接调用桌面产品 DLL 打开原生分页预览窗口、WASM 设计器及系统打印。",
            ExampleCategory.WebHost => "ASP.NET Core 服务端调用报表 DLL 生成 HTML、PDF、交互查看器与在线设计会话。",
            ExampleCategory.Templates => "演示 JSON、XML、FRX 模板的加载、格式互转、内存编辑与副本保存。",
            ExampleCategory.Data => "演示集合对象、DataTable/DataView 筛选、DataSet 主从关系、嵌套对象与多外部源。",
            ExampleCategory.Components => "演示图形标签、26 种条码/二维码、8 种图表、交叉表矩阵、合并表格与内嵌子报表。",
            ExampleCategory.Layout => "演示分页预览、分组汇总、追加页面、FPX 快照、书签水印、主动中止与旧纸断打。",
            ExampleCategory.Scripting => "演示可信 C# 脚本执行、报表事件扩展以及精准定位错误表达式。",
            ExampleCategory.Export => "演示同一套代码导出全部 31 种文件格式，以及 Excel 冻结窗格和 PDF 加密选项。",
            ExampleCategory.Delivery => "演示无设备离线打印参数校验，以及文件系统、邮件、Webhook 三种传输管线。",
            _ => string.Empty
        };
    }
}
