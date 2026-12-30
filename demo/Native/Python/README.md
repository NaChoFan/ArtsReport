# Python 销售清单

先按[双运行时说明](../../../docs/native-runtime.md)准备 Windows x64 的 AOT 或 JIT 部署目录。使用 Python 3.9 或以上的 x64 解释器，绑定只需标准库。从仓库根目录打开 PowerShell。

```powershell
$repo = $PWD.Path
Set-Location "$repo/artifacts/native-demo/JIT"
python "$repo/demo/Native/Python/main.py"
python "$repo/demo/Native/Python/main.py" html
python "$repo/demo/Native/Python/main.py" script
```

默认生成 `sales-python.pdf`，`html` 生成 `sales-python.html`。已有文件不会覆盖。将路径中的 `JIT` 改为 `AOT` 可验证另一种模式。选装脚本后 `script` 会执行固定可信代码并输出 `42`。未安装时会报告缺少脚本组件。

唯一的可选参数还支持 `preview` 和 `design`。命令行没有主窗口，传入的 owner 为 0，设计时允许 F5 使用示例数据。**显式传入 `print` 会直接提交一份打印任务。**

程序始终在当前目录读取 `hello.artsreport.json`、`items.json` 并写入导出文件。若运行时另行部署，请设置 `ARTSREPORT_RUNTIME_DIR` 指向可信的 DLL 目录。可用 `ARTSREPORT_SDK_DIR` 指向含 `python` 的 SDK 根目录。
