# C/C++ SDK

`include/artsreport_native.h` 定义稳定 C ABI、错误码和函数签名。C++ 项目可直接包含该头文件，并链接发布出的 Native 动态库。

## 示例

`samples/artsreport_native_example.c` 演示：

- 查询打印机。
- 生成 HTML 预览。
- 导出 PDF。
- 读取 `fa_last_error` 错误信息。

Windows 编译示例：

```powershell
cl /I sdk\c\include sdk\c\samples\artsreport_native_example.c ArtsReportPrint.lib
```

Linux 编译示例：

```bash
cc -I sdk/c/include sdk/c/samples/artsreport_native_example.c -L ./publish -lArtsReportPrint -o artsreport_native_example
```
