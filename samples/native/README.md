# Native C ABI 示例

本目录提供 `Printing.Native` 动态库的最小调用示例，用于验证多语言可以通过 C ABI 接入打印、HTML 预览和 PDF 导出能力。

## 动态库文件名

```text
Windows: ArtsReportPrint.dll
Linux:   libArtsReportPrint.so
macOS:   libArtsReportPrint.dylib
```

## 发布动态库

在仓库根目录执行：

```powershell
.\scripts\publish-native.ps1 -RuntimeIdentifier win-x64
```

发布完成后，将产物目录中的动态库复制到示例程序的运行目录，或通过环境变量传入完整路径。

可用`-OutputDirectory`指定独立发布目录；C#示例第二个参数可指定独立HTML/PDF输出目录，防止覆盖旧验收产物。示例不默认调用真实打印。

C#示例可追加第三参数`--verify-expressions`，核验17项常量表达式、FRX格式/参数、正式C# SDK参数与非法模板错误返回。Python示例`python/verify_native.py`接收DLL绝对路径与独立目录，生成参数预览/PDF；两个示例均不提交打印任务。

可再追加`--verify-xml`，运行基础XML参数和逐格文本/容器/普通表/虚线/Matrix数据绑定组合，检查实际HTML与PDF签名。此标记已接入Native CI；Windows本轮通过，其他平台仍需各自验证，不因样本有这个入口便宣称全部平台已通过。

可再追加`--verify-table-rows`，实调人工原生FRX行前换页与保留组，验证两种宽表页序的HTML四片段/正文顺序和PDF四页。20261022.2 Windows验证库已通过；运行新增探针前应重建示例，不要让旧可执行文件忽略新增标志。Native CI已加入此标志，仍不执行实际打印。

`--verify-table-columns`使用新的行列双轴分页人工样本，同时检验列PageBreak/KeepColumns、固定首列、两种页序与PDF四页。与行探针共用验证入口，Native CI同时传入两个参数；只声明实际运行过的平台，不把CI配置当作跨平台已验收。

`--verify-table-spans`验证普通表RowSpan在行边界跨页时接续剩余正文：两种二维页序、HTML四片段及Span-A至Span-J各出现一次、PDF四页。探针不调用打印。

`--verify-json-schema`经实际加载的C ABI验证FRX Decimal精度、日期类型格式化、非法日期拒绝、DataJson误传已有JSON文件路径时HTML/PDF入口明确失败，以及失败后正常请求恢复。只用仓库非敏感样本，不打印；必须重建示例并使用含相应修复的新Native库。CI已增加该标志，不等同所有平台实调成功。

20261023.3探针还覆盖嵌套JSON字段与大小写重复键拒绝。`--verify-table-behavior`另实调两个页序各四种标题轴组合，以及CanBreak=false关闭自动高度切行但保留显式行换页的HTML/PDF页结构。Windows独立验证库已实际运行通过；旧库/旧示例不会因源码或CI参数更新而自动升级。关闭自动分页可能超出物理纸面，不能把结构测试当作完整出纸证明。

`--verify-frx-strict`使用明确负向FRX样本检查运行时HTML/PDF拒绝通用非实线边框及ManualBuild，必须返回对应诊断而不是任何错误均算通过；拒绝不产生新文件，后续正常实线HTML恢复。20261023.4 Windows独立库实际通过；本轮不是虚线绘制已实现。C ABI宿主必须检查返回码，不能因为旧目标文件还存在就继续使用或打印。

`table-values-aot/TableValueAot.csproj`是独立Native AOT工作簿探针，必须以原生可执行文件运行。直接生成10份四页XLSX，分别验证金额/日期/累计时长/数字文字/布尔与两种页序，每份只有一个原生值、三个显示字符串；运行步骤见该目录README。它不代表C ABI增加了XLSX导出接口，也不替代Office视觉或跨平台实跑。

## 示例内容

- `csharp/`：C# P/Invoke 调用示例。
- `c/`：C 语言调用示例。

两个示例都覆盖：

- `fa_get_printers`
- `fa_render_preview_html`
- `fa_export_pdf`
- `fa_last_error`

`fa_print_pdf` 需要真实 PDF 文件和打印环境，示例中保留调用封装但不默认提交打印。
