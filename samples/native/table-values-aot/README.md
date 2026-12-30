# AOT 工作簿原值探针

此控制台直接调用同一套FRX导入、Layout和XLSX导出库。它不是新增C ABI函数，也不依赖打印机或Office安装。运行时要求`RuntimeFeature.IsDynamicCodeSupported=false`，普通`dotnet run`明确拒绝，避免把JIT通过冒充AOT通过。

Windows示例（在仓库根目录，使用独立手工验证目录，不覆盖归档产物）：

```powershell
dotnet publish samples/native/table-values-aot/TableValueAot.csproj -c Release -r win-x64 --self-contained true -o .artifacts/manual-value-probe/win-x64 -m:1
if ($LASTEXITCODE -ne 0) { throw 'AOT发布失败' }
& .artifacts/manual-value-probe/win-x64/TableValueAot.exe samples/fastreport/advanced-native-table-value-owner.frx .artifacts/manual-value-probe/workbooks
if ($LASTEXITCODE -ne 0) { throw 'AOT工作簿验证失败' }
```

可按实际平台更换RID及可执行文件名。Native CI已接入，不表示所有平台已实际通过。

探针针对金额、日期、累计时长、数字文字和布尔值，各跑AcrossThenDown/DownThenAcross两种页序，生成10份XLSX。每份直接打开ZIP中的工作表XML，检查四个工作表、一个原生值、三个显示字符串，以及布局中的显示文字和单次求值。累计时长明确使用`[h]:mm:ss` Excel格式；没有把不等价的默认TimeSpan常量格式强行当作原生Excel时长。

这里验证结构化值归属，不证明真实Office显示、Excel特定区域格式外观或大数据性能。低层布局使用默认字体估算，验证对象为短文本；视觉需另用真实字体测量与客户端验收。
