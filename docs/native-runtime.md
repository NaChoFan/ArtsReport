# 多语言进程内报表

[十种语言的最小示例](../demo/Native/README.md)共用 14 个入口。Windows x64 使用平台调用约定，32 位 Windows 使用 stdcall。经典易语言选择[单独的 x86 JIT 部署](../demo/Native/Eyuyan/README.md)。新版本的 AOT 按运行库所在目录查找组件，原生设计器在 Windows 上默认将 WebView2 数据保存在当前用户的 LocalAppData 下。宿主可以设置绝对路径 WEBVIEW2_USER_DATA_FOLDER 覆盖这个位置。

## C++、Rust 进程内模态报表

Windows x64 的两个示例共用 [C 接口](../sdk/c/include/artsreport_runtime.h)。调用线程传入主窗口 HWND，预览与设计都在业务进程内打开。窗口关闭前调用保持阻塞并处理消息，关闭或出错后恢复主窗原来的可用状态。原生桌面入口当前一次只允许一个会话。

## 直接运行

在仓库根目录使用 PowerShell 7。构建需要 global.json 指定的 .NET SDK、Visual Studio C++ x64 工具和 Windows SDK、Rust MSVC x64 工具链。设计需要 WebView2。JIT 模式另需 .NET 8 x64 Runtime。

```powershell
./scripts/restore-runtime-demos.ps1 -EnableScripts -OutputDirectory ./artifacts/native-demo
./artifacts/native-demo/AOT/Demo.Cpp.exe
./artifacts/native-demo/JIT/artsreport-rust.exe
```

每个目录都有 C++ 和 Rust 两个程序。运行后点「预览」检查两行销售明细，合计 5 件、42.00 元。关闭后点「设计」，可以编辑模板并按 F5 使用示例明细。修改只保存到选中的模板，使用演示副本时请留意同一目录的两个程序共享文件。测试不要点打印或静默打印。

省略 `-EnableScripts` 生成两套无脚本应用。只需要其中一种时再传 `-Mode AOT` 或 `-Mode JIT`。使用新输出目录以免原有模板或依赖被覆盖。

[还原项目](../demo/Native/RuntimePackages.csproj)锁定同版 NuGet 包，脚本使用隔离缓存，从包内 `tools/sdk` 编译绑定。[C++](../demo/Cpp/main.cpp) 和 [Rust](../demo/Native/Rust/src/window.rs) 启动时都从 EXE 所在目录装载 `ArtsReport.Runtime.dll`。同进程选定一套实现后不切换、不卸载。旧版 `ArtsReportPrint` 和 `DesktopHost` 仍可单独部署。

## 选择发行内容

| 选择 | 从 ArtsReport.Runtime.WinX64 复制的目录内容 | 脚本方式 | 能力值 |
| --- | --- | --- | --- |
| AOT | `tools/aot` | 无 | 9 |
| AOT 启用脚本 | `tools/aot` | 自包含 ScriptHost | 13 |
| JIT | `tools/jit-base` | 无 Roslyn | 10 |
| JIT 启用脚本 | `tools/jit` | 进程内 Roslyn | 14 |

- [原生包](https://www.nuget.org/packages/ArtsReport.Runtime.WinX64/0.1.0-preview.9)的 `notices` 随运行时分发。保留 JIT 的 runtimeconfig、deps 和所有依赖。此桥接方式适用于由本地可执行文件启动 CoreCLR 的宿主，已加载 CoreCLR 的 .NET 应用请直接使用托管 API。
- 复制同版 `ArtsReport.Designer.Assets/tools/designer` 到 EXE 旁的 `designer`。WebView2 的浏览器辅助进程由平台管理。设计器的文件与业务数据授权沿用现有机制。
- AOT 需要执行脚本时，复制同版 `ArtsReport.Integration/tools/ScriptHost/win-x64` 内的文件到 EXE 旁的 `ScriptHost`。脚本宿主按需启动。JIT 不启动它。
- 其他系统可复用 C 接口定义。此次发布和真实窗口验收范围为 Windows x64，尚未提供其他平台的原生模态窗口适配。

## 调用与授权

1. 调用 `ar_capabilities`，按位检查 AOT、JIT、脚本、桌面支持。返回 0 时立即在同线程读取 `ar_last_error`。字符串使用 UTF-8，以零结尾，输出缓冲区由调用方分配。
2. 调用 `ar_create`、`ar_load`、`ar_register_data` 和 `ar_set_parameter`。数据为对象数组。每个句柄独占使用，重新加载清除上一次的授权和准备页。用 `ar_destroy` 释放，禁止跨实现传递句柄。
3. 通过 `ar_show_dialog` 传入所有者线程自己的顶级 HWND 与 `AR_PREVIEW` 或 `AR_DESIGN`。仅在设计需要数据样本时添加 `AR_DESIGN_SAMPLE`。快捷入口 `ar_dialog` 接受 Items 数据，设计时可指定尚不存在的文件。
4. 非交互报表用 `ar_prepare` 后接 `ar_export_prepared`。导出格式 1 为 PDF，2 为 HTML。导出不重新执行脚本，不覆盖已有文件。`ar_print` 一次提交 1–999 份，重新以关闭脚本的方式准备。确认需打印时才调用。
5. 只有可信模板才传 `AR_TRUSTED_SCRIPT`。`ar_execute_script` 是独立的显式脚本入口，不给后续模板授权。禁止将来自网页或用户输入的任意代码转交给它。成功为 0，参数错误为 1，运行失败为 2，缓冲区不足为 3，能力缺失为 4。失败后读取本线程的错误，禁止因缓冲不足自动重放有副作用的脚本。

AOT 默认单次使用宿主。只有显式调用 `ar_set_host_key` 设置可信范围，且同时传入 `AR_TRUSTED_SCRIPT | AR_REUSE_TRUSTED_HOST` 才允许复用。托管端对应 `Report.ScriptHostReuseKey`。同一范围、同一脚本摘要的已重置宿主才会被独占租用。最多保留两个空闲进程，空闲 60 秒过期。取消、超时、脚本异常或协议错误时淘汰，禁止自动重放。信任键应包含租户、可信模板和引用版本。进程内静态状态可能跨次保留，独立进程也有当前用户权限，不能作为不可信脚本的安全沙箱。

## 验收与维护

```powershell
foreach ($mode in 'AOT','JIT') {
    $dir = "./artifacts/native-demo/$mode"
    ./tests/native-sdk/runtime-api.ps1 -RuntimeDirectory $dir -Mode $mode -Scripts With
    foreach ($lang in 'Cpp','Rust') {
        ./tests/native-sdk/test-runtime-windows.ps1 -Directory $dir -Language $lang -Mode $mode -EvidenceDirectory ./artifacts/native-evidence
    }
}
```

窗口测试要求可交互的桌面，串行检查所有者、主窗禁用及恢复、真实内容和 PID。无脚本部署用 `-Scripts Without` 运行 ABI 测试。制作公开包时，先调用 `scripts/prepare-designer.ps1 -PublicVersion <版本> -OutputDirectory <新目录>` 清除链接阶段的调试信息。接着用 `scripts/pack-nuget.ps1` 生成常规包，再用 `scripts/pack-runtime.ps1 -Version <版本> -DesignerRoot <包含 wwwroot 的发布目录> -OutputDirectory <独立包目录>` 生成原生包。源代码构建可通过 `-p:ArtsReportEnableScripts=false` 去掉脚本实现。
