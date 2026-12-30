# 桌面应用接入与模板保存

原生宿主请先参阅 [C ABI 双运行时和进程内模态窗口](native-runtime.md)。

WinForms、WPF 和 Avalonia 各自提供带设计器和预览窗口的 `Report`。以 `0.1.0-preview.10` 为例，在项目中安装对应的 NuGet 包即可。桌面按钮可直接调用窗口 API，无需单独启动 Web 服务。从 `0.1.0-preview.9` 起，Avalonia 通过本机回环地址向 WebView 提供设计器静态资源，无需安装 ASP.NET Core 运行时。

## 选择入口

| 应用 | 类型 | 完整示例 |
| --- | --- | --- |
| WinForms | `ArtsReport.WinForms.Report` | [窗体事件](../demo/WinForms/Views/DemoForm.cs) |
| WPF | `ArtsReport.Wpf.Report` | [窗口事件](../demo/Wpf/Views/MainWindow.xaml.cs) |
| Avalonia | `ArtsReport.Avalonia.Report` | [窗口事件](../demo/Avalonia/Views/MainWindow.axaml.cs) |

在宿主的 UI 线程创建和打开窗口。在异步窗口操作结束前，保持报表实例和数据集存活。每个窗口独立使用一个实例，同一实例上的操作按顺序执行。只需要导出文件时可直接使用 `ArtsReport.Integration.Report`，详见[系统接入指南](integration-guide.md)。

## 打开和预览

### 指定文件名设计单据

在 Avalonia 的 UI 线程上使用对应桌面包的 `Report`。下面的 `template` 是宿主已校验的路径，`data` 是允许设计人员查看的 `DataSet`。从 `0.1.0-preview.7` 起，设计新模板和编辑已有模板可以共用以下代码。

```csharp
using var report = new ArtsReport.Avalonia.Report();
await report.LoadOrCreateAsync(template);
report.RegisterData(data, "ds", enableAllTables: true);
await report.DesignAsync();
```

已有文件按 `LoadAsync` 的严格规则读取，再按模板中的表名映射注册数据。文件缺失时，设计器使用标准空白页并将 `FileName` 设为指定的绝对路径。支持新建 `.json`、`.xml` 和 `.frx`。只有保存时才创建目录和文件，放弃草稿不会留下空模板。两个窗口同时新建同名模板时，首次保存成功的一方保留文件，另一方会收到保存失败提示。

模板损坏、占用或无法访问时应向用户报告错误。预览、打印和导出已有模板继续使用 `LoadAsync`，避免把缺少模板当成空白单据。宿主无需访问 `Document.Pages`、监听窗口打开事件或反射访问 WebView。

Windows 上保留 Avalonia 应用模板的 `app.manifest` 和 `supportedOS` 声明。如果从空项目起步，参考 [Demo 的应用清单](../demo/Avalonia/app.manifest)及[项目文件](../demo/Avalonia/Demo.Avalonia.csproj)中的 `ApplicationManifest`。已有清单时只需核对兼容性声明，保留宿主原有的权限设置。缺少声明时原生 WebView 可能在创建子窗口时失败。普通 .NET 和 Native AOT 都需要安装 WebView2 Runtime。

预览时可重新加载已保存的模板。运行数据应在加载完成后注册。

```csharp
using var report = new ArtsReport.Avalonia.Report();
await report.LoadAsync(template);
report.RegisterData(data, "ds");
await report.ShowAsync();
```

## 模板保存

| 操作 | 文件和编辑状态 |
| --- | --- |
| 保存 | 写入当前目标。成功后更新报表并继续编辑。写入失败时保留编辑内容。 |
| 另存副本 | 将副本写入另一个文件，保留当前编辑目标。 |
| 保存并关闭 | 写入成功后关闭窗口。 |
| 放弃修改 | 丢弃上一次保存以来的修改。已写入文件的内容保持不变。 |
| 取消关闭 | 继续编辑。 |

`FileName` 记录文件加载、新建草稿或保存成功后的绝对路径。通过流或正文加载时，文件名提示用于选择模板格式。业务系统应自行授权保存目标，不接受浏览器提交的任意物理路径。

业务模板库需要区分草稿和正式版本时，可先对工作副本调用 `LoadOrCreateAsync`。确认用户权限和编辑基准版本后再发布。关闭窗口本身不能证明文件已经保存成功。

## 部署与检查

请分发应用的完整发布目录，包括托管程序集、原生依赖和 `designer` 资源。Windows 设计器需要 WebView2 Runtime。C++ 与 Rust 的 [进程内模式](native-runtime.md)使用 Avalonia 显示预览和设计。旧版 C++ 部署仍需要与 SDK 匹配的 [DesktopHost](../demo/Cpp/README.md)。

首次集成时，先用副本验证打开、修改、保存、取消关闭和重新读取。再检查数据绑定、分页和预览结果。普通打印与静默打印都会向系统提交作业，操作前请核对目标队列、纸张、份数和设备状态。
