# C 示例

## Windows 编译

```powershell
cl samples\native\c\artsreport_native_sample.c
```

运行：

```powershell
.\artsreport_native_sample.exe path\to\ArtsReportPrint.dll
```

## Linux/macOS 编译

```bash
cc samples/native/c/artsreport_native_sample.c -ldl -o artsreport_native_sample
```

运行：

```bash
./artsreport_native_sample ./libArtsReportPrint.so
```

macOS 把动态库路径替换为 `./libArtsReportPrint.dylib`。
