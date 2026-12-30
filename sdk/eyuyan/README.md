# 经典易语言 · Windows x86 JIT

经典易语言生成 32 位程序，详见[火山平台迁移文档](https://doc.voldp.com/e_To_vol/why.html)。请使用与宿主同位宽的 x86 JIT 构建。已发布的 `ArtsReport.Runtime.WinX64 0.1.0-preview.9` 无法加载到经典易语言进程。把变量改为长整数也不会改变进程位宽。

- [ArtsReport.dll.txt](ArtsReport.dll.txt) 提供 [14 个接口](../c/include/artsreport_runtime.h) 的未修饰 `stdcall` 声明和所需 Windows API。只给 `ar_create` 的输出整数勾选“传址”。`字节集` 直接传入数据地址，不再勾选“传址”。
- [ArtsReport.e.txt](ArtsReport.e.txt) 提供独立程序集。文本按 Windows 当前 ANSI 代码页转换到 UTF-8，末尾补零。简体中文示例宜使用简体中文系统区域。JSON 数据文件按原始 UTF-8 字节读取。
- 启动时调用一次 `AR_初始化`。库目录来自 `ARTSREPORT_RUNTIME_DIR`，未设置时取当前目录。仅从可信目录加载。每个句柄独占使用，操作失败后先用 `AR_检查` 读取同线程错误，最后始终执行一次 `ar_destroy`。
- `ar_show_dialog` 第二个参数可传本程序窗口句柄。预览模式为 1，设计模式为 2，标志 1 显式允许样本数据。打印时 `ar_print` 的第二个参数是以零结尾的 UTF-8 队列名地址，传 0 使用模板或系统默认值。
- `AR_执行脚本` 只执行显式传入的可信脚本，输出上限为 65535 个 UTF-8 字节。容量不足时不要自动重试。默认发布不带脚本，执行脚本返回状态 4。

示例、x86 发布和导入步骤见 [SalesEyuyan](../../demo/Native/Eyuyan/README.md)。
