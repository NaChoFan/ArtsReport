namespace Demo.Examples.Catalog;

/// <summary>
/// 表示报表功能示例的业务分类，用于在桌面端、Web 端与命令行目录中组织导航结构。
/// </summary>
public enum ExampleCategory
{
    /// <summary>
    /// 桌面窗口与交互能力（预览窗、WASM 设计器、打印机与确认打印）。
    /// </summary>
    DesktopUi = 0,

    /// <summary>
    /// Web 服务端与浏览器交互能力（HTML 预览、交互查看器、在线设计器、服务端打印）。
    /// </summary>
    WebHost = 1,

    /// <summary>
    /// 模板加载、格式转换与内存持久化（JSON、XML、FRX）。
    /// </summary>
    Templates = 2,

    /// <summary>
    /// 数据绑定与多源数据查询（对象集合、DataTable/DataView、DataSet 主从、嵌套对象、CSV/XML/REST/SQL）。
    /// </summary>
    Data = 3,

    /// <summary>
    /// 报表常用与商业组件（发货标签、条码/二维码、图表、交叉表矩阵、表格与子报表）。
    /// </summary>
    Components = 4,

    /// <summary>
    /// 分页排版、分组汇总、准备快照与旧纸断打。
    /// </summary>
    Layout = 5,

    /// <summary>
    /// 报表事件、可信 C# 脚本与表达式错误诊断。
    /// </summary>
    Scripting = 6,

    /// <summary>
    /// 多格式导出与格式专用选项（31 种 RenderFormat、Excel 冻结窗格、PDF 密码权限）。
    /// </summary>
    Export = 7,

    /// <summary>
    /// 离线打印演练与文件/邮件/Webhook 传输管线。
    /// </summary>
    Delivery = 8
}
