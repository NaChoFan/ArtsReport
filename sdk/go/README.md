# Go 绑定

适用 Windows amd64、Go 1.21 或更高版本。使用标准库 `syscall` 和 `runtime.Pinner`，无需 cgo。项目通过本地 `replace` 引用此模块，见[销售清单示例](../../demo/Native/Go/README.md)。

`artsreport.Load(directory)` 从可信目录加载 `ArtsReport.Runtime.dll`，绑定 [v1 的 14 个入口](../c/include/artsreport_runtime.h)。保留完整运行目录及 notices，每个进程选择一种运行时。用 `Capabilities()` 检查 AOT、JIT、Scripts 和 Desktop 位。

```go
report, err := engine.Create()
if err != nil { return err }
defer report.Close()
if err := report.Load(template); err != nil { return err }
if err := report.RegisterData("Items", itemsJSON); err != nil { return err }
if err := report.Prepare(0); err != nil { return err }
return report.ExportPrepared(output, artsreport.PDF)
```

报表句柄独占使用。运行时失败后在同一 OS 线程读取 `ar_last_error`，通过 `*artsreport.Error` 返回错误码及诊断。`ShowDialog` 和单次 `Dialog` 调用均在关窗后返回。传入非零 HWND 时，从创建主窗前就应使用 `runtime.LockOSThread()` 保持窗口的线程归属。

设计样本和模板脚本分别授权。只执行可信脚本，指定 `SetHostKey` 并启用 `ReuseTrustedHost` 前需确保模板允许共享进程状态，禁止跨租户复用。脚本结果含结束符最多 64 KiB，容量不足时不会重放。
