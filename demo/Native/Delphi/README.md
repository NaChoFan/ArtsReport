# 销售清单 · Delphi

使用 Windows x64 版 Delphi 或带 Win64 目标的 [Free Pascal](https://www.freepascal.org/down/x86_64/win64.html)。将完整的 [AOT 或 JIT 桌面运行时](../../../docs/native-runtime.md) 放进单独目录，JIT 需要 .NET 8 x64。设计器需要 WebView2。请将 EXE 放在运行时目录中，保留 `designer` 和可选的 AOT `ScriptHost` 子目录。

从仓库根目录运行 PowerShell 7，按实际部署位置设置 `$runtime`。选择一个编译命令即可。使用 Delphi IDE 时，打开 [SalesDelphi.dpr](SalesDelphi.dpr)，选择 Win64 并把 `sdk/delphi` 加入单元搜索路径。

```powershell
$runtime = (Resolve-Path 'artifacts/demo-0.1.0-preview.9-win-x64/AOT').Path
$units = (New-Item -ItemType Directory -Force .artifacts/delphi-units).FullName
# Delphi Win64
dcc64 -B -Usdk\delphi "-E$runtime" "-N0$units" demo\Native\Delphi\SalesDelphi.dpr
# 或 Free Pascal
fpc -Twin64 -Px86_64 -B -Fusdk/delphi "-FU$units" "-FE$runtime" demo/Native/Delphi/SalesDelphi.dpr
```

运行目录应有 [模板](../hello.artsreport.json) 和 [数据](../items.json)。DLL 默认从当前目录加载，也可将 `ARTSREPORT_RUNTIME_DIR` 指向可信运行时目录。

```powershell
# 编译完成后、签名之前嵌入 Windows 兼容性清单，桌面窗口需要其中的 supportedOS。
./demo/Native/Add-Manifest.ps1 -Executable "$runtime/SalesDelphi.exe"
Set-Location $runtime
.\SalesDelphi.exe         # sales-delphi.pdf
.\SalesDelphi.exe html    # sales-delphi.html
.\SalesDelphi.exe script  # 已安装脚本组件时输出 42
```

`pdf` 是默认操作，已有同名文件时停止。另可传 `preview` 预览或 `design` 携带样本设计，控制台示例的父窗口为 0。只有显式传 `print` 才会向默认队列提交一份真实打印作业。

[SDK 接入说明](../../../sdk/delphi/README.md)
