# C# SDK

`ArtsReport.NativeSdk` 是对 Native C ABI 的 P/Invoke 薄封装。它负责加载动态库、转换 UTF-8 字符串、自动扩容输出缓冲区，并把非零返回码转换为 `NativeCallException`。

## 示例

```csharp
using ArtsReport.NativeSdk;

using ArtsReportNativeClient client = ArtsReportNativeClient.Load("ArtsReportPrint.dll");

string printersJson = client.GetPrintersJson();
client.RenderPreviewHtml(template, dataJson, "preview.html", new NativeRenderOptions
{
    TemplateFileName = "invoice.artsreport.json",
    DataSourceName = "Items",
});
client.ExportPdf(template, dataJson, "preview.pdf", new NativeRenderOptions
{
    TemplateFileName = "invoice.artsreport.json",
    DataSourceName = "Items",
});
```

`PrintPdf` 需要真实 PDF 文件和本机打印环境：

```csharp
client.PrintPdf("preview.pdf", printerName: null, new NativePrintOptions { Copies = 1 });
```
