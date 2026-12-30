# 销售清单 · 经典易语言

示例在易语言 32 位进程中调用 x86 JIT DLL。目标机要安装 **.NET 8 x86 运行时**，设计器还需要 WebView2。请使用源码构建 x86 运行时，勿混入 Win64 DLL。

## 生成运行时目录

构建机需要 PowerShell 7、仓库指定的 .NET SDK、.NET 8 win-x86 Host Pack 和 Visual Studio 2022 的 MSVC x86/x64 工具。下面的命令从仓库根目录执行。若已有包含 `wwwroot` 的设计器发布目录，可直接将它传给 `-DesignerRoot`。

```powershell
dotnet publish src/ArtsReport.Designer.WebAssembly/ArtsReport.Designer.WebAssembly.csproj -c Release -o .artifacts/eyuyan/wasm
./scripts/publish-runtime-x86.ps1 -DesignerRoot .artifacts/eyuyan/wasm -OutputDirectory .artifacts/eyuyan/jit
```

输出路径必须尚不存在。默认不含脚本组件。若要运行 `script`，在发布命令末尾加 `-EnableScripts` 并选择另一个新目录。保留其中的 DLL、JSON、`designer` 和样本文件。

## 录入并运行

1. 新建 Windows 控制台程序。用 UTF-8 编辑器打开[DLL 命令](../../../sdk/eyuyan/ArtsReport.dll.txt)，将文本粘贴到“DLL 命令”页。若 IDE 不接受整段粘贴，按各组声明录入。仅 `ar_create` 的输出报表参数勾选“传址”。
2. 新建普通程序集，粘贴[SDK 程序集](../../../sdk/eyuyan/ArtsReport.e.txt)。用 [SalesEyuyan.e.txt](SalesEyuyan.e.txt) 替换默认启动程序集，保留唯一的 `_启动子程序`。这些文件是可复制的文本源码，不能直接改名为二进制 `.e` 工程。
3. 将程序编译为 `SalesEyuyan.exe`，放入上一步的 x86 输出目录。以此目录作为工作目录，它已包含 `hello.artsreport.json` 和 `items.json`。也可将 `ARTSREPORT_RUNTIME_DIR` 设置为可信 DLL 绝对目录。

```powershell
# 编译完成后、签名之前嵌入 Windows 兼容性清单，桌面窗口需要其中的 supportedOS。
./demo/Native/Add-Manifest.ps1 -Executable .artifacts/eyuyan/jit/SalesEyuyan.exe
Set-Location .artifacts/eyuyan/jit
.\SalesEyuyan.exe         # 默认 pdf，生成 sales-eyuyan.pdf
.\SalesEyuyan.exe html    # 生成 sales-eyuyan.html
.\SalesEyuyan.exe script  # 仅在启用脚本的目录运行，输出 42
```

导出不覆盖同名文件。另可传 `preview` 或 `design` 显示模态预览或携带样本的设计器。控制台示例传入父窗口 0。只有显式传 `print` 才会提交一份真实打印作业。

[声明、编码和句柄用法](../../../sdk/eyuyan/README.md)
