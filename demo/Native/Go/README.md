# Go 销售清单

使用 Windows amd64、Go 1.21 或更高版本及 .NET 8 x64 Runtime。准备好[运行时目录](../../../docs/native-runtime.md)后，从仓库根目录在 PowerShell 执行以下命令。示例通过 [go.mod](go.mod) 引用仓库中的 SDK，无需下载第三方模块。

```powershell
$env:ARTSREPORT_RUNTIME_DIR = (Resolve-Path .\artifacts\demo-0.1.0-preview.9-win-x64\JIT).Path
go -C demo/Native/Go build -o ../../../.artifacts/sales-go.exe .
Set-Location demo/Native
..\..\.artifacts\sales-go.exe
```

[main_windows_amd64.go](main_windows_amd64.go) 读取工作目录的 `hello.artsreport.json` 和 `items.json`。无参数或加 `pdf` 生成 `sales-go.pdf`，加 `html` 生成 `sales-go.html`。重跑前请改名保留已有输出。

加 `preview` 打开预览，`design` 允许设计器使用样本数据，保存将写回打开的模板。`script` 执行固定的可信 C# 并输出 42。**只有 `print` 会直接向打印队列提交一份报表。**

未设置环境变量时从当前目录加载运行时。可将路径末尾改为 `AOT` 用于自包含部署。preview.9 的 AOT 版本需要把同版 `ScriptHost/` 和 `designer/` 放到 `sales-go.exe` 旁才能使用相应功能。设计器还需要 WebView2。
