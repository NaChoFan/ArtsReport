# Java 绑定

Windows x64 使用 JDK 21 的 FFM 预览 API，无需 JNA 或 Maven。把 `artsreport/` 加入 Java 源目录，编译时加 `--enable-preview --release 21`，运行时加 `--enable-preview --enable-native-access=ALL-UNNAMED`。完整命令见[销售清单示例](../../demo/Native/Java/README.md)。

`ArtsReport.load(Path)` 从指定目录加载 `ArtsReport.Runtime.dll`，绑定 [v1 的 14 个入口](../c/include/artsreport_runtime.h)。请保留整套运行时及 notices，每个进程只选一个目录。用 `capabilities()` 检查 AOT、JIT、SCRIPTS 和 DESKTOP 位。使用平台线程调用，错误立即从同一线程的 `ar_last_error` 读取。

```java
ArtsReport engine = ArtsReport.load(runtimeDir);
try (Report report = engine.create()) {
    report.load(template);
    report.registerData("Items", itemsJson);
    report.setParameter("Caption", "销售清单 · Java");
    report.prepare(0);
    report.exportPrepared(output, ArtsReport.PDF);
}
```

`report.showDialog(owner, mode, flags)` 会等到窗口关闭。传非零 HWND 时必须在所属线程调用。只需打开单个模板时也可用 `engine.dialog(...)`。设计样本和模板脚本分别授权。仅执行可信脚本，明确允许共享静态状态时才通过 `setHostKey` 和 `REUSE_TRUSTED_HOST` 请求复用，禁止跨租户混用。脚本结果缓冲区为 64 KiB，包含结尾零字符，容量不足时不会重放。
