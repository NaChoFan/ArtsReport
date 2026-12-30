# Web 示例

项目只引用 `ArtsReport.AspNetCore` 版本 `0.1.0-preview.10`。在本目录运行 `dotnet run`，打开[本机示例](http://127.0.0.1:5188/)。

1. 点击“预览”，核对两行商品，合计 5 件、42.00 元。
2. 点击“设计”，按 F5 使用相同的明细预览。修改后可用设计器的“保存”在浏览器中保存文件。打开 XML 或 FRX 时默认建议 `.artsreport.json` 文件名，可自行改选格式。页面上的“预览”和“打印”也能读取未保存的修改。
3. “选择报表文件”可以打开 JSON、XML、FRX 文件。浏览器只提交文件名和正文，服务端不按上传的文件名读写磁盘。
4. “打印”打开浏览器打印对话框。“静默打印”会立即向运行服务的电脑的默认打印机提交作业。

## 接入已有应用

[Program.cs](Program.cs) 注册 `builder.Services.AddArtsReport()`，再用 `app.MapArtsReport("/designer")` 挂载设计器。设计和预览只需加载模板、注册数据和返回结果。

```csharp
using var report = new WebReport();
await report.LoadContentAsync(template.Content, template.FileName, token);
report.RegisterJsonData("Items", itemsJson);
return await report.DesignAsync(token);
```

把最后一行改成 `return await report.PreviewAsync(token);` 即可得到可打印的 HTML。业务明细仅用于预览及打印，保存时不会写进模板。

示例只允许本机同源请求。部署到业务系统时，请校验登录用户、模板归属、数据范围和保存权限。需要服务器保存时可通过 `LoadAsync` 加载服务端指定的可信路径，或配置 `SaveAsync` 回调写入业务存储。

如需模拟子路径部署，运行 `dotnet run -- --PathBase /erp/reports`，访问[子路径示例](http://127.0.0.1:5188/erp/reports/)。保留地址末尾的斜线。
