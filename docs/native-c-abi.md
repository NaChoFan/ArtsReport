# ArtsReport 原生 C ABI

Windows x64 进程内预览、设计、可信脚本与 NuGet SDK 请使用 [双运行时 C ABI](native-runtime.md)。下文记录原有的打印和导出接口。

[公共头文件](../sdk/c/include/artsreport_native.h) 定义跨语言入口。C ABI 接收模板正文、JSON 和文件路径，返回整数错误码。首次集成可从 [C++ 和 Rust 控制台示例](../demo/Native/README.md)开始，这两个示例只生成 HTML 和 PDF。

## 发布与部署

在目标操作系统上运行 [publish-native.ps1](../scripts/publish-native.ps1)。以 Windows x64 为例，以下命令会将库和原生依赖放到 `artifacts/native/win-x64/`。

```powershell
./scripts/publish-native.ps1 -RuntimeIdentifier win-x64
```

进程架构须与库匹配。请保留同一发布目录内的原生依赖。各平台的库名如下。

```text
Windows: ArtsReportPrint.dll
Linux:   libArtsReportPrint.so
macOS:   libArtsReportPrint.dylib
```

## 通用约定

- 所有字符串使用 UTF-8。
- 所有函数返回 `int` 错误码。
- 返回值 `0` 表示成功。
- 返回值大于 `0` 表示失败。
- 调用失败后使用 `fa_last_error` 获取最近一次中文错误。
- 需要输出字符串的函数使用调用方传入的缓冲区。
- 如果缓冲区不足，函数返回 `3`。调用方应提供更大的缓冲区后重试。
- 调用方应传入已授权的绝对路径。导出会写入指定文件，避免使用已有业务文件作为输出目标。

## 错误码

```c
#define FA_SUCCESS 0
#define FA_INVALID_ARGUMENT 1
#define FA_OPERATION_FAILED 2
#define FA_BUFFER_TOO_SMALL 3
```

## 基础函数

### fa_last_error

失败后请在同一线程立即读取错误消息，再执行其他接口。缓冲区大小以字节计算，须为 UTF-8 末尾的空字符预留空间。

```c
int fa_last_error(char* buffer, int buffer_size);
```

## 打印函数

### fa_get_printers

获取打印机列表，返回 JSON 数组。

```c
int fa_get_printers(char* buffer, int buffer_size);
```

以下是可能返回的设备信息。

```json
[
  {
    "name": "Microsoft Print to PDF",
    "isDefault": true,
    "status": "Unknown"
  }
]
```

列表来自当前进程用户可见的 Windows 或 CUPS 队列。成功时列表可以为空。`Unknown` 表示未查询设备在线状态。Linux 和 macOS 需要安装 CUPS 客户端。查询发生错误时请检查返回码。

### fa_print_report

从模板和数据准备布局后向本机队列提交报表。该函数会实际打印。使用新 C++ SDK 时应同步升级原生库，旧库缺少这个入口时直接打印会报错。

```c
int fa_print_report(const char* template_content, const char* data_json,
                    const char* printer_name, const char* options_json);
```

模板正文、数据及参数沿用导出入口的 UTF-8 约定。`options_json` 在同一对象中接收模板和打印选项，例如 `{"templateFileName":"invoice.frx","dataSourceName":"Items","copies":2}`。队列按 `printer_name`、选项 `printerName`、模板默认、系统默认的顺序选择。Windows 从布局向 PrintDocument 绘制，Linux 和 macOS 将矢量 PostScript 交给 CUPS。

### fa_print_pdf

将已有 PDF 文件提交给打印队列，文件由调用方管理。

```c
int fa_print_pdf(const char* pdf_path, const char* printer_name, const char* options_json);
```

Windows 使用系统关联的 PDF 程序，通过 `print` 或 `printto` 启动打印。目标电脑须安装支持相应操作的 PDF 程序。返回成功仅表示打印程序已启动，仍需核对队列。Linux 和 macOS 使用 CUPS 提交 PDF。

Windows 的 PDF 打印仅支持一份。报表布局打印及 CUPS 文件打印可通过 `{"copies":2}` 指定份数，允许范围为 1 到 99 份，并受设备能力限制。暂不接受显式页码范围、双面、纸型或方向覆盖。提交成功不保证出纸，失败或超时后请先核对队列，避免重复打印。

## 预览函数

### fa_render_preview_html

从模板和数据生成 HTML 预览文件。该函数只生成预览内容，不负责弹出浏览器或窗口。

```c
int fa_render_preview_html(
    const char* template_content,
    const char* data_json,
    const char* output_html_path,
    const char* options_json);
```

`template_content` 为 JSON、XML 或 FRX 模板内容。模板格式通过 `options_json.templateFileName` 判断。

渲染选项中的 `parameters` 接受字符串或 `null` 值，只覆盖本次运行的模板参数。以下选项为 `Items` 数据源指定模板格式和标题。

```json
{"templateFileName":"invoice.frx","dataSourceName":"Items","parameters":{"Caption":"业务标题"}}
```

输入字段使用 camelCase，也接受 PascalCase。打印机列表始终使用 camelCase。未设置的选项可直接省略，避免用 `null` 覆盖整数和布尔值的默认值。

## PDF 函数

### fa_export_pdf

从模板和数据生成 PDF 文件。

```c
int fa_export_pdf(
    const char* template_content,
    const char* data_json,
    const char* output_pdf_path,
    const char* options_json);
```

`template_content` 为 JSON、XML 或 FRX 模板内容。模板格式通过 `options_json.templateFileName` 判断。

## 示例与 SDK

- [C](../sdk/c/samples/artsreport_native_example.c)展示如何调用头文件中声明的函数。
- [Windows C++ 桌面示例](../demo/Cpp/README.md)通过配套的 `DesktopHost` 打开预览和设计窗口。
- [多语言 SDK](../sdk/README.md)提供 C#、Python 和 Node.js 等语言的调用方式。各封装支持的入口请以对应版本的源码为准。
