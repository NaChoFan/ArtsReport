# 艺报表系统接入指南

## 新项目从这里开始

首次接入请阅读[安装与集成入门](quick-start-integration.md)。[控制台](../demo/QuickStart/)、[桌面](../demo/README.md)和 [Web 示例](../demo/Web/) 统一引用 `ArtsReport.*` NuGet 包 `0.1.0-preview.10`。无需本地打包或编译引擎。本地开发使用 `src/ArtsReport.*` 下的项目引用。示例按项目文件中的版本还原，修改引擎源码不会改变已发布的 NuGet 包。

升级时请同步更新所有直接引用的 `ArtsReport.*` 包，包括数据提供程序和设计器资源。默认会在输出前检查无条件汇总直接引用的已声明输入列。若旧模板曾将缺列当成空值，请先核对数据映射，再决定是否使用[显式必需列或兼容模式](dataset-registration.md)。已有整单预览可直接确认打印，刷新后请重新核对。

## 选择集成方式

| 目标 | 入口 | 宿主负责的工作 |
| --- | --- | --- |
| 控制台或后端导出 | [QuickStart](../demo/QuickStart/Program.cs) | 验证模板和数据访问权限，返回文件或写入指定目录 |
| 设计、预览和打印 | [桌面应用](desktop-dll-integration.md) | 管理 UI 线程、模板路径、可见字段和打印确认 |
| 浏览器集成 | [本地 Web 示例](../demo/Web/README.md) | 托管同源设计器，处理身份认证、数据访问和模板持久化 |
| Windows x64 原生桌面 | [C ABI 双运行时](native-runtime.md) | C++、Rust 通过 NuGet 取得同版 SDK 和原生库，选择 AOT 或 JIT，脚本按需选装 |
| 其他语言 | [Native C ABI](native-c-abi.md) | 按操作系统和进程架构部署动态库，检查每次调用的错误码 |

## 无界面导出

从仓库根目录运行以下命令，使用[销售单模板](../demo/templates/sales.artsreport.json)和[两行订单数据](../samples/integration/orders.json)生成 HTML。输出文件必须是新路径。

```powershell
dotnet run --project samples/integration/HostIntegrationSmoke.csproj -- demo/templates/sales.artsreport.json samples/integration/orders.json Items .artifacts/integration-check/sales.html
```

将输出扩展名改为 `.pdf`、`.xlsx`、`.docx`、`.csv`、`.svg` 或 `.png` 可测试其他格式。示例不会打开窗口、枚举设备或提交打印作业。退出码和失败用例见[样例说明](../samples/integration/README.md)。

在服务程序中，每次请求创建独立的 `Report`。以下代码假设宿主已取得获准使用的模板正文 `templateText`、商品 JSON 数组 `ordersJson` 和请求取消令牌 `ct`。

```csharp
using ArtsReport.Integration;
using ArtsReport.Rendering;

using var report = new Report();
await report.LoadContentAsync(templateText, "sales.artsreport.json", ct);
report.RegisterJsonData("Items", ordersJson);
report.SetParameter("Caption", "销售清单");
var pdf = await report.RenderAsync(RenderFormat.Pdf, ct);
```

`pdf.Content` 是可直接写入响应的字节。`Items` 应与模板数据源的内部名称一致。传给 `RegisterJsonData` 的值是 JSON 正文。若应用持有业务对象，显式投影可以限定暴露的字段。

```csharp
report.RegisterData("Items", orders, item => new Dictionary<string, object?>
{
    ["Name"] = item.Name,
    ["Quantity"] = item.Quantity,
    ["Amount"] = item.UnitPrice * item.Quantity
});
```

在渲染前选择一种绑定方式。金额建议使用 `decimal`，特别注意跨语言传递 JSON 大数时的精度。表名、必需列和数据关系见 [DataSet 接入](dataset-registration.md)。

## 数据库连接

`ArtsReport.Integration` 默认不安装业务数据库驱动。每个 `Report` 的数据库注册表初始为空，模板连接默认关闭。应用已经取得数据时，直接注册结果即可。运行时绑定会覆盖对应的 SQL 数据源，无需向模板写入业务连接字符串。

### 为运行时提供连接

需要执行可信模板中的 SQL 时，由应用引用相应驱动。在加载模板后、准备或导出前设置 `CreateDbConnection`。以下示例使用 `Microsoft.Data.SqlClient`，连接字符串由宿主从自己的配置读取。

```csharp
report.CreateDbConnection = (source, _) => source.Name == "Orders"
    ? new Microsoft.Data.SqlClient.SqlConnection(ordersConnectionString)
    : throw new InvalidOperationException("未授权的数据源。");
```

回调优先于模板连接。每次应创建新的未打开连接，报表负责打开和释放。此方式无需启用 `EnableDatabaseConnections`，也不会授予设计器浏览数据库的权限。宿主仍需审核实际查询，并限制数据库账号权限。

### 在设计器中使用数据库

需要测试连接、浏览表结构或预览查询时，额外引用同版本的 `ArtsReport.Data.Providers` 和所需数据库驱动。方言包负责数据库元数据适配，应用负责连接。以下示例将 SQLite 连接固定到应用配置的只读数据库。

```csharp
report.DatabaseProviders.Register(
    new ArtsReport.Data.Providers.SqliteProviderFactory(
        _ => new Microsoft.Data.Sqlite.SqliteConnection(readOnlyConnectionString)));
```

只有需要在运行时按可信模板的连接定义取数时，才设置 `report.EnableDatabaseConnections = true`。使用无参方言工厂时，宿主须先配置对应的 `DbProviderFactories`。完整实现见[订单示例的连接白名单](../demo/SqlParameters/Data/SalesDatabase.cs)和[仓储单据示例](../samples/Warehouse/README.md)。

## 设计器与打印

桌面端在 UI 线程调用 `LoadOrCreateAsync(path)`，注册获准展示的数据后打开设计器。保存成功才写入目标文件。预览或打印已有模板时使用 `LoadAsync(path)`，避免文件缺失时生成空白单据。详见[指定文件名设计单据](desktop-dll-integration.md#指定文件名设计单据)。

### 嵌入 ASP.NET Core

引用 [ArtsReport.AspNetCore](../src/ArtsReport.AspNetCore/NUGET.md) 即可获得引擎和设计器。在启动时调用 `builder.Services.AddArtsReport()`，在认证后、业务响应包装前调用 `app.MapArtsReport("/report/_artsreport")`。使用网关时请先还原站点的 PathBase 和原始协议。

MVC 和 Minimal API 共用以下业务代码。这里的 `path` 由宿主根据已授权的模板标识解析，`dataSet` 仅包含允许该用户查看的数据。

```csharp
using var report = new ArtsReport.AspNetCore.WebReport();
await report.LoadOrCreateAsync(path, token);
report.RegisterData(dataSet, "ds");
report.SetParameter("FontName", fontName);
return await report.DesignAsync(token);
```

预览、导出时使用 `LoadAsync` 打开已有模板，最后分别调用 `PreviewAsync`、`ExportAsync(RenderFormat.Pdf)`。需要沿用已有图片接口时，`ExportImagesAsync(paged: true)` 返回逐页 PNG，默认返回一张长图。使用服务端文件时默认原子写回，首次创建不覆盖其他窗口先保存的文件。已有文件默认以后一次保存为准。需要逐次鉴权或版本冲突检测时，由 `SaveAsync` 回调使用当前保存请求中的服务处理。

[Web 示例](../demo/Web/README.md)通过同源页面传递模板内容。普通打印打开浏览器对话框，静默打印则向运行服务的电脑提交任务。业务系统应在服务器端重新校验用户权限和允许的数据源，不接受来自网页的物理文件路径或任意连接字符串。

## 部署前检查

1. 确认示例与宿主依赖的版本一致，保留设计器和运行平台所需的完整依赖。可对照 [preview.10 清单](releases/0.1.0-preview.10.json)核对签名包哈希。
2. 用实际业务结构的脱敏样本检查空值、金额、汇总和跨页记录。按打印设备确认纸张、页边距、字体和条码可读性。
3. 只给经审核的模板授予脚本、文件和数据库访问权限。模板脚本具有宿主账户的权限。
4. 打印提交后核对队列及出纸情况。状态不明时先检查已有作业，避免重复提交。
