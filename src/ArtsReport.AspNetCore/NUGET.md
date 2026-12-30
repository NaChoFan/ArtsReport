# ArtsReport.AspNetCore

为 .NET 8 的 MVC 或 Minimal API 应用提供同源 WASM 报表设计器、HTML 预览、PDF 等格式的导出和 PNG 打印图片。只需引用这个包。发布时保留随包输出的 `designer` 目录。

```sh
dotnet add package ArtsReport.AspNetCore --version 0.1.0-preview.10
```

## 在已有应用中打开设计器

下面的本机示例按固定的服务端路径打开模板，文件不存在时首次保存才会创建。生产应用请对业务入口执行身份、模板读写权限和防伪校验。

```csharp
using ArtsReport.AspNetCore;
using ArtsReport.Rendering;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddArtsReport();
var app = builder.Build();
app.MapArtsReport("/report/_artsreport");

string path = Path.Combine(app.Environment.ContentRootPath, "Reports", "receipt.frx");
app.MapPost("/report/{action}", async (string action, CancellationToken token) =>
{
    using var report = new WebReport();
    if (action == "design") await report.LoadOrCreateAsync(path, token);
    else await report.LoadAsync(path, token);
    report.RegisterJsonData("Items", """[{"Name":"笔记本","Qty":2}]""");

    return action switch
    {
        "design" => await report.DesignAsync(token),
        "preview" => await report.PreviewAsync(token),
        "pdf" => await report.ExportAsync(RenderFormat.Pdf, token),
        _ => (IResult)Results.NotFound()
    };
});
app.Run();
```

MVC 控制器可直接 `return await report.DesignAsync(token);`。已有 DataSet 时可用 `report.RegisterData(dataSet, "ds");` 替换示例的 JSON 注册。用 `report.SetParameter("FontName", fontName);` 提供运行和预览参数。仅注册允许设计人员看到的数据，F5 临时快照最多 32 张表、每表 1000 行、合计 1 MiB。行和参数值不写入模板。默认不执行模板脚本，不代理外部查询。

## 文件和业务存储

- 文件模式只写回服务端打开的路径。不要把未经校验的请求字段用作路径。旧版 Web FRX 可在加载前设置 `UseLegacyFrx = true`，设计时按本次数据集重建表字典。
- 使用 `LoadContentAsync(content, fileName, token)` 从数据库或上传正文加载。默认从浏览器保存设计 JSON。设置 `SaveAsync` 回调可接管持久化，参数为保存请求的 HttpContext、原格式正文和取消令牌。通过当前保存请求重新检查权限及业务版本，避免捕获打开请求的服务和数据。
- `ExportImagesAsync(paged: true, token)` 按页返回 PNG 字节，默认返回一张长图。服务端本机队列可使用 `GetPrintersAsync` 和 `PrintAsync`，应单独授权。

在 PathBase、身份认证之后和业务响应包装之前调用 MapArtsReport。设计窗口按应用实例保留，最多 64 个，空闲 30 分钟或累计 4 小时后失效。多实例请配置会话亲和。避免记录带片段的 iframe 地址、会话头和预览正文。
