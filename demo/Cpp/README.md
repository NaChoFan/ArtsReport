# C++ 最小集成示例

[从 NuGet 构建进程内 AOT 与 JIT 两套 C++ 示例](../../docs/native-runtime.md)。下文的 DesktopHost 部署步骤用于兼容旧版。

运行 Demo.Cpp.exe，默认选中程序目录的 hello.artsreport.json。点击 **选择文件** 可改用自己的 JSON、XML 或 FRX 模板。按钮和事件在 [main.cpp](main.cpp)，布局在 [ReportDialog.rc](ReportDialog.rc)。

默认的[销售清单模板](hello.artsreport.json)通过 `Items` 表显示商品。[原生 SDK](../../sdk/cpp/Report.hpp) 的 `RegisterData` 接收这个表的 UTF-8 JSON 数组。每行的 `Amount` 是该行总金额。点击 **预览** 或在设计器按 **F5**，应看到两行商品，共 5 件、42.00 元。

```cpp
Report report(library);
report.Load(selectedFile);
report.RegisterData(items);  // items 是 main.cpp 顶部的两行商品，表名固定为 Items。
report.Show();
```

| 按钮 | 事件 | 加载模板后的调用 |
| --- | --- | --- |
| 设计 | OnDesign | `report.DesignWithPreviewData()`，允许 F5 使用模拟数据，保存时只写回模板 |
| 预览 | OnPreview | `report.Show()`，每次读取最新文件 |
| 打印 | OnPrint | 选定队列后调用 `report.Print(printer)`，取消时不提交 |
| 静默打印 | OnSilentPrint | `report.Print()`，直接向默认打印机提交一份 |

示例只给随附模板传入商品。选择其他文件后使用 `report.Design()`，原生打印传入 `report.RegisterData("")` 跳过绑定，静态模板无需定义 Items。接入自己的单表模板时，将表的内部名设为 `Items`，在相应按钮中传入自己的数据。窗口协议按换行分帧，数组正文请使用单行 JSON。仅在设计人员有权查看数据时调用 `DesignWithPreviewData()`，此方法需要新版 DesktopHost。

打印调用 `fa_print_report`，请部署配套的 Native 动态库及其图形依赖。提交成功后，实际出纸仍需核对设备。

## 构建

在 Windows 安装 MSVC x64、Windows SDK、.NET SDK 和 WebView2 运行时。在仓库根目录运行下列命令，将 `$native` 指向已经验证的原生库目录。

```powershell
$native = 'D:/ArtsReport/native'
dotnet build src/ArtsReport.DesktopHost/ArtsReport.DesktopHost.csproj -c Release
./demo/Cpp/build.ps1 -OutputDirectory .artifacts/cpp-example -NativeDirectory $native -DesktopHostDirectory src/ArtsReport.DesktopHost/bin/Release/net8.0-windows
```

[原生 SDK](../../sdk/cpp/Report.hpp) 需要同一发行版的 ArtsReportPrint.dll、libSkiaSharp.dll 和 libHarfBuzzSharp.dll。预览和设计还依赖配套的 DesktopHost 目录。托管 NuGet 包不提供这三个原生文件。
