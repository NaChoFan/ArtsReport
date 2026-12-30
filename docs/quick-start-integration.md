# 艺报表安装与集成入门

## 1. 先选一个项目

| 我想做什么 | 可独立运行的项目 | 示例引用 |
| --- | --- | --- |
| 在控制台或后端导出 PDF、Excel | [QuickStart](../demo/QuickStart/README.md) | ArtsReport.Integration，preview.10 |
| Windows 窗口内设计、预览、打印 | [WinForms](../demo/WinForms/) 或 [WPF](../demo/Wpf/) | ArtsReport.WinForms 或 ArtsReport.Wpf，preview.10 |
| 在 Avalonia 中使用同一套设计器 | [Avalonia](../demo/Avalonia/) | ArtsReport.Avalonia，preview.10 |
| 在浏览器打开模板、预览与打印 | [ASP.NET Core](../demo/Web/) | [ArtsReport.AspNetCore](../src/ArtsReport.AspNetCore/NUGET.md)，preview.10 |
| 用 C++ 或 Rust 生成 HTML 和 PDF | [原生控制台示例](../demo/Native/README.md) | C++ Report 或 Rust FFI 调用原生库 |
| 从其他语言调用 | [原生 SDK](../sdk/README.md) | 随应用携带对应平台的原生库 |

## 2. 生成第一张销售清单

已有仓库时，从根目录运行 `dotnet run --project demo/QuickStart`。仓库的 [global.json](../global.json) 指定 9.0.315 系列 SDK，程序面向 .NET 8。首次还原需要 NuGet.org。无需编译引擎、启动服务器或配置打印机。

仓库外可将 [QuickStart](../demo/QuickStart/) 的项目文件、Program.cs 和 hello.artsreport.json 复制到同一空目录，运行 `dotnet run`。打开终端打印的 PDF 路径，核对两行商品合计 **5 件、42.00 元**。示例通过 CopyToOutputDirectory 随程序附带模板。

## 3. 接入自己的 .NET 8 应用

在控制台项目目录安装包并复制[销售模板](../demo/QuickStart/hello.artsreport.json)，按 [QuickStart 项目文件](../demo/QuickStart/Demo.QuickStart.csproj) 设置模板的输出复制规则。

```sh
dotnet add package ArtsReport.Integration --version 0.1.0-preview.10
```

```csharp
using ArtsReport.Integration;
using ArtsReport.Rendering;

using var report = await Report.FromFileAsync(Path.Combine(AppContext.BaseDirectory, "hello.artsreport.json"));
report.RegisterJsonData("Items", """[{"Name":"笔记本","Quantity":2,"Amount":30},{"Name":"签字笔","Quantity":3,"Amount":12}]""");
report.SetParameter("Caption", "门店销售单");
var pdf = await report.RenderAsync(RenderFormat.Pdf);
await File.WriteAllBytesAsync("sales.pdf", pdf.Content);
```

`Items` 是模板内部源名，`Amount` 是每行总价。如果把首行的 `Amount` 拼成 `Amout`，本例会在输出前提示数据源、行号与缺失列。需要同时约束商品名称时，可在渲染前调用 `report.SetRequiredFields("Items", "Name")`。详见[字段校验与兼容模式](dataset-registration.md)。一个请求使用一个 Report，按顺序调用。API 可直接返回 `pdf.Content`。

## 4. 在桌面应用里打开设计器

在 Windows WinForms 项目中引用 `ArtsReport.WinForms` 版本 `0.1.0-preview.10`，安装 WebView2 Runtime。选择可写目录下的现有模板或新文件名。在 UI 线程的按钮事件中传入模板路径和获准展示的 DataSet。

```csharp
using var report = new ArtsReport.WinForms.Report();
await report.LoadOrCreateAsync(templatePath);
report.RegisterData(dataSet, "Sales", enableAllTables: true);
await report.DesignAsync();
```

展开“数据”，把字段拖到明细带，按 F5，保存后重开文件。试用请使用副本，保存会写回所选文件。新模板在首次保存时创建，取消不留空文件。预览或打印已有模板时用 `LoadAsync(templatePath)` 严格加载，再注册数据并调用 `ShowAsync()` 或 `PrintAsync()`。三个桌面包都自带窗口，只有使用无界面的 Integration.Report 自行承载窗口时才需要 `IReportWindowService`。详见[数据集接入](dataset-registration.md)。

## 5. Web 接入和源码开发

执行 `dotnet run --project demo/Web`，打开终端给出的地址，点击“预览”。普通打印使用浏览器对话框，静默打印会实际提交至服务所在电脑的默认设备。示例保留本机和同源校验，生产环境须由业务方提供鉴权、数据和持久化。

引擎和 NuGet 包统一使用 `ArtsReport.*` 命名空间。示例项目引用固定版本的包。要调试本地引擎代码，可在开发用的测试项目中引用 `src/` 下的相应工程，避免同时引用同一组件的 NuGet 包和源码。

## 6. 接入注意事项

- 生产环境先校验模板和数据权限。仅为审核过的模板授权 C# 脚本，运行账户应具有恰当的权限。
- 默认不安装业务数据库驱动。应用可以直接注册查询结果。需要让模板执行 SQL 时，由应用安装驱动并提供[受控的数据库连接](integration-guide.md#数据库连接)。
- 保存模板时会保留模板原有的连接配置。请勿将密码或生产连接字符串写入共享模板。
- 金额建议使用 .NET `decimal`。经过 JavaScript `Number` 转换的高精度金额可能已被舍入。
- 升级时同步更新直接引用的 ArtsReport 包。可查阅 [preview.10 包清单](releases/0.1.0-preview.10.json) 核对下载版本和哈希。

## 7. 更多资料

- [系统接入指南](integration-guide.md)说明数据绑定、数据库连接、桌面和 Web 的边界。
- [桌面接入](desktop-dll-integration.md)说明新建草稿、保存、关闭和部署。
- [无界面接入样例](../samples/integration/README.md)提供导出命令和异常输入检查。
- [原生库](native-c-abi.md)与[多语言 SDK](../sdk/README.md)用于跨语言调用。
