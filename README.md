# ArtsReport · 艺报表

ArtsReport 是面向 .NET 的跨平台报表引擎。用可视化设计器制作模板，在应用中绑定数据、分页和预览，再导出为 PDF、Excel、Word 或图片。桌面程序和 Web 应用共用同一套 WebAssembly 设计器。

## 运行设计器

仓库使用 [global.json](global.json) 指定的 .NET SDK，主要目标框架为 .NET 8。在仓库根目录运行以下命令，打开终端显示的本地地址即可新建或打开模板。

```sh
dotnet run --project src/ArtsReport.Designer.WebAssembly
```

可用 [销售单模板](demo/templates/sales.artsreport.json) 试用设计器。模板支持 JSON、XML 和 FastReport FRX 导入。不同格式的支持范围有差异，迁移时请核对样例输出。只为审核过的模板启用 C# 脚本。

## 接入应用

- .NET 应用从 [QuickStart](demo/QuickStart/Examples/SalesList.cs) 开始。程序集、NuGet 包和命名空间统一使用 `ArtsReport.*`。
- [交互式示例](demo/README.md) 提供控制台、Web、WPF、WinForms、Avalonia 和 C++ 入口。
- [多语言 SDK](sdk/README.md) 提供 C ABI 和各语言调用示例。

## 构建与测试

在 Windows 上用以下命令构建完整解决方案并运行测试。部分桌面项目需要 Windows 桌面运行时。引擎与设计器可独立使用。

```sh
dotnet build ArtsReport.slnx -m:1
dotnet test ArtsReport.slnx --no-build -m:1
```

需要从源码生成本地 NuGet 包时，在 PowerShell 7 中运行 `./scripts/pack-nuget.ps1`。示例会读取新生成的本地包版本。
