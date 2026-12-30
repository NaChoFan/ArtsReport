# Java 销售清单

安装 Windows x64 JDK 21 和 .NET 8 x64 Runtime。准备好[运行时目录](../../../docs/native-runtime.md)后，从仓库根目录在 PowerShell 执行以下命令。

```powershell
$env:ARTSREPORT_RUNTIME_DIR = (Resolve-Path .\artifacts\demo-0.1.0-preview.9-win-x64\JIT).Path
javac --enable-preview --release 21 -encoding UTF-8 -d .artifacts/java -sourcepath sdk/java demo/Native/Java/Sales.java
Set-Location demo/Native
java --enable-preview --enable-native-access=ALL-UNNAMED -cp ../../.artifacts/java Sales
```

[Sales.java](Sales.java) 读取工作目录的 `hello.artsreport.json` 和 `items.json`。无参数或加 `pdf` 生成 `sales-java.pdf`，加 `html` 生成 `sales-java.html`。重跑前请改名保留已有输出。

在 `Sales` 后加 `preview` 打开预览，`design` 把样本传给设计器，保存将写回打开的模板。`script` 执行固定的可信 C# 并输出 42。**只有 `print` 会直接提交一份真实打印任务。**

未设置环境变量时从当前目录加载运行时。可将路径末尾改为 `AOT` 来导出，无需 .NET Runtime。preview.9 的 AOT 版会在宿主程序旁查找 `ScriptHost` 和 `designer`，运行 Java 的脚本和设计示例建议使用 JIT 目录。设计器还需要 WebView2。
