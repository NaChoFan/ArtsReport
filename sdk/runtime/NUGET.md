# ArtsReport.Runtime.WinX64

Windows x64 下的 C ABI、多语言绑定和两种进程内报表运行时。通过 NuGet 还原后，从 `tools/sdk` 编译绑定，只复制以下一个运行目录中的内容到应用程序目录。每个进程只选一种，运行期间不要卸载 DLL。

| 目录 | 要求 | C# 脚本 |
| --- | --- | --- |
| `tools/aot` | Native AOT，自包含 | 默认关闭。按需复制同版 ArtsReport.Integration 包的 `tools/ScriptHost/win-x64` 内容至应用旁的 `ScriptHost/` |
| `tools/jit-base` | .NET 8 x64 Runtime | 不包含 Roslyn |
| `tools/jit` | .NET 8 x64 Runtime | 进程内 Roslyn |

设计器需 WebView2 和同版 ArtsReport.Designer.Assets 包中的 `tools/designer` 目录，放到应用旁并保持文件结构。调用 `ar_capabilities` 查询实际能力。用 `ar_create`、`ar_load` 和 `ar_register_data` 初始化，`ar_show_dialog` 接收所有者 HWND，关闭后返回。最后调用 `ar_destroy`。所有字符串均为 UTF-8。完整签名及返回码见 `tools/sdk/c/include/artsreport_runtime.h`。

脚本按次显式授权。只执行可信脚本，ScriptHost 与应用享有相同系统权限。不要在不同用户或租户间共享复用键。设计样本也需显式传入。分发时请保留 notices 中的声明。

在 `tools/sdk` 下选择 c、cpp、rust、delphi、go、java、python 或 node。Java 使用 JDK 21 预览接口，Node.js 在 node 目录运行 npm install 安装 Koffi。C# 另用同版 ArtsReport.NativeSdk 的 NativeReport。经典易语言需要单独的 x86 JIT 构建，不能加载此 x64 包。使用 `ar_last_error` 时应在产生错误的线程上读取。
