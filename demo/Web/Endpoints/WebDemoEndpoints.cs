using System.Diagnostics;
using Demo.Examples.Catalog;
using Demo.Web.Models;
using Demo.Web.Services;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace Demo.Web.Endpoints;

/// <summary>
/// 集中注册 Web 交互式演示台的 HTTP 端点，包含统一元数据/在线调参接口以及简洁直观的直调 REST 路由。
/// </summary>
public static class WebDemoEndpoints
{
    /// <summary>
    /// 将全部示例元数据、在线运行、在线设计器保存与独立直调接口映射到 ASP.NET Core 路由表。
    /// </summary>
    /// <param name="app">已配置安全中间件与静态资源的 <see cref="WebApplication"/>。</param>
    public static void Map(WebApplication app)
    {
        MapPlaygroundApi(app);
        MapDesignerAndPrintApi(app);
        MapDirectIntegrationApi(app);
    }

    /// <summary>
    /// 映射交互式演示台核心接口：返回完整示例卡片元数据、源码，并支持在线传参运行任意示例。
    /// </summary>
    /// <param name="app">目标 Web 应用。</param>
    private static void MapPlaygroundApi(WebApplication app)
    {
        app.MapGet("/api/examples", () => Results.Json(WebExampleCatalog.BuildMetadataDtos()));

        app.MapPost("/api/examples/{id}/run", async (string id, WebExampleRunRequest? request, CancellationToken token) =>
        {
            // 服务端打印必须走带显式确认字段的 /api/print 接口，不允许绕过确认。
            if (string.Equals(id, "web-server-print", StringComparison.OrdinalIgnoreCase))
            {
                return Results.BadRequest(new { error = "服务端打印请通过带明确确认标记的 /api/print 接口提交。" });
            }

            ExampleDescriptor? example = WebExampleCatalog.FindById(id);
            if (example is null)
            {
                return Results.NotFound(new { error = $"未找到示例：{id}" });
            }

            IReadOnlyDictionary<string, string> arguments = BuildEffectiveArguments(example, request?.Parameters);
            var stopwatch = Stopwatch.StartNew();
            ExampleExecutionResult execution = await example.ExecuteAsync(arguments, token);
            stopwatch.Stop();

            string? base64Content = execution.OutputBytes is { Length: > 0 }
                ? Convert.ToBase64String(execution.OutputBytes)
                : null;

            return Results.Json(new ExampleRunResponseDto
            {
                Summary = execution.Summary,
                DetailLog = execution.DetailLog,
                ElapsedMilliseconds = stopwatch.ElapsedMilliseconds,
                OutputFileName = execution.OutputFileName,
                ContentType = execution.ContentType,
                HtmlPreview = execution.HtmlPreview,
                IsInteractiveViewer = execution.IsInteractiveViewer,
                Base64Content = base64Content,
                SavedFilePath = execution.SavedFilePath
            });
        });

        app.MapGet("/api/source", () => Results.Text(WebReportExamples.ReadEmbeddedSource(), "text/plain; charset=utf-8"));

        // 兼容按文件名直接查询和生成全部 56 项离线示例的接口（供集成回归与离线工具使用）。
        app.MapGet("/api/features", () => ExampleCatalog.AllCliExamples.Select(item => new
        {
            item.Title,
            fileName = item.DefaultFileName ?? item.Id,
            sourceName = Path.GetFileNameWithoutExtension(item.SourceFileDisplayName),
            source = item.ReadSource()
        }));

        app.MapPost("/api/features/{fileName}", async (string fileName, CancellationToken token) =>
        {
            ExampleDescriptor? item = ExampleCatalog.FindCliExample(fileName);
            if (item is null)
            {
                return Results.NotFound("该示例不存在。");
            }

            ExampleExecutionResult result = await item
                .ExecuteAsync(item.CreateDefaultArguments(), token);

            byte[] bytes = result.OutputBytes ?? [];
            string resolvedName = result.OutputFileName ?? fileName;
            return Path.GetExtension(resolvedName).ToLowerInvariant() switch
            {
                ".html" => Results.Bytes(bytes, "text/html; charset=utf-8"),
                ".txt" => Results.Bytes(bytes, "text/plain; charset=utf-8"),
                _ => Results.File(bytes, "application/octet-stream", resolvedName)
            };
        });
    }

    /// <summary>
    /// 映射在线 WASM 设计器会话、安全持久化以及需二次确认的服务端打印接口。
    /// </summary>
    /// <param name="app">目标 Web 应用。</param>
    private static void MapDesignerAndPrintApi(WebApplication app)
    {
        app.MapPost("/api/design", async (SaveTemplateRequest? input, CancellationToken token) =>
        {
            string? requestedId = input?.TemplateId;
            string validatedId = TemplateIdValidator.ResolveOrCreate(requestedId);
            string storagePath = TemplateIdValidator.GetStoragePath(validatedId);

            using var report = new Report();
            if (string.IsNullOrWhiteSpace(requestedId))
            {
                string defaultTemplate = Path.Combine(AppContext.BaseDirectory, "templates", "hello.artsreport.json");
                await report.LoadAsync(defaultTemplate, token);
                Directory.CreateDirectory(Path.GetDirectoryName(storagePath)!);
                await report.SaveAsync(storagePath, token);
            }
            else
            {
                if (!File.Exists(storagePath))
                {
                    return Results.NotFound("模板不存在。");
                }

                await report.LoadAsync(storagePath, token);
            }

            string content = await report.SaveContentAsync("report.artsreport.json", token);
            return Results.Json(new { templateId = validatedId, path = storagePath, content });
        });

        app.MapPost("/api/save", async (SaveTemplateRequest? input, CancellationToken token) =>
        {
            try
            {
                (string templateId, string savedPath) = await WebReportExamples.SaveTemplateCopyAsync(
                    input?.TemplateId,
                    input?.Content,
                    token);

                return Results.Json(new { templateId, path = savedPath });
            }
            catch (FileNotFoundException)
            {
                return Results.NotFound("模板不存在。");
            }
        });

        app.MapPost("/api/print", async (ParameterAndPrintRequest? input, CancellationToken token) =>
        {
            if (input is null || !input.Confirmed)
            {
                return Results.BadRequest("请先在页面确认打印。");
            }

            var result = await WebReportExamples.PrintOnServerDefaultQueueAsync(copies: 1, token);
            return Results.Text(result.Message, "text/plain; charset=utf-8");
        });
    }

    /// <summary>
    /// 映射直观的单职责 REST 示例端点，方便开发人员直接参考或使用 curl / Postman 调试单步 API。
    /// </summary>
    /// <param name="app">目标 Web 应用。</param>
    private static void MapDirectIntegrationApi(WebApplication app)
    {
        app.MapPost("/api/create", () => Results.Text(WebReportExamples.CreateReportInstance(), "text/plain; charset=utf-8"));

        app.MapPost("/api/load", async (CancellationToken token) =>
            Results.Text(await WebReportExamples.LoadTemplateAsync(token), "text/plain; charset=utf-8"));

        app.MapPost("/api/data", async (CancellationToken token) =>
        {
            RenderResult result = await WebReportExamples.BindObjectDataAndRenderHtmlAsync(cancellationToken: token);
            return Results.Bytes(result.Content, result.ContentType);
        });

        app.MapPost("/api/parameter", async (ParameterAndPrintRequest? input, CancellationToken token) =>
        {
            string caption = input?.Caption ?? "由 Web 演示台传入的标题";
            RenderResult result = await WebReportExamples.SetCaptionParameterAndRenderHtmlAsync(caption, token);
            return Results.Bytes(result.Content, result.ContentType);
        });

        app.MapPost("/api/script", async (CancellationToken token) =>
            Results.Text(await WebReportExamples.ExecuteTrustedScriptAsync(token), "text/plain; charset=utf-8"));

        app.MapPost("/api/pdf", async (CancellationToken token) =>
        {
            RenderResult result = await WebReportExamples.ExportPdfAsync(cancellationToken: token);
            return Results.File(result.Content, "application/pdf", "report.pdf");
        });

        app.MapPost("/api/preview", async (CancellationToken token) =>
        {
            RenderResult result = await WebReportExamples.RenderHtmlPreviewAsync(token);
            return Results.Bytes(result.Content, result.ContentType);
        });

        app.MapPost("/api/viewer", async (CancellationToken token) =>
        {
            string html = await WebReportExamples.RenderInteractiveViewerAsync(cancellationToken: token);
            return Results.Content(html, "text/html; charset=utf-8");
        });

        app.MapPost("/api/printers", async (CancellationToken token) =>
            Results.Json(await WebReportExamples.GetServerPrintersAsync(token)));
    }

    /// <summary>
    /// 将默认参数与调用方在线提交的参数合并，未传项自动使用规格默认值。
    /// </summary>
    /// <param name="example">目标示例描述符。</param>
    /// <param name="overrides">浏览器提交的参数键值对。</param>
    /// <returns>合并后的完整参数字典。</returns>
    private static Dictionary<string, string> BuildEffectiveArguments(
        ExampleDescriptor example,
        Dictionary<string, string>? overrides)
    {
        Dictionary<string, string> effective = example.CreateDefaultArguments();
        if (overrides is null)
        {
            return effective;
        }

        foreach (ExampleParameterSpec spec in example.Parameters)
        {
            if (spec.IsEditable && overrides.TryGetValue(spec.Name, out string? supplied) && supplied is not null)
            {
                effective[spec.Name] = supplied;
            }
        }

        return effective;
    }
}
