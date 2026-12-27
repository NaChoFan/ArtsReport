using System.Text;
using Demo.Examples.Catalog;
using Demo.Web.Models;
using ArtsReport.Rendering;

namespace Demo.Web.Services;

/// <summary>
/// 组合 Web 服务端核心示例（含在线 WASM 设计器与交互查看器）与全量通用报表场景，形成 Web 演示台的统一目录。
/// </summary>
public static class WebExampleCatalog
{
    /// <summary>
    /// 获取 Web 演示台的全部示例描述符列表。
    /// </summary>
    public static IReadOnlyList<ExampleDescriptor> All { get; } = BuildAll();

    /// <summary>
    /// 按唯一 ID 查找示例描述符。
    /// </summary>
    /// <param name="id">示例唯一标识。</param>
    /// <returns>匹配的示例；未找到时返回 <see langword="null"/>。</returns>
    public static ExampleDescriptor? FindById(string id)
    {
        return All.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 将所有示例转换为前端界面可直接渲染的元数据 DTO 集合。
    /// </summary>
    /// <returns>包含用途、签名、参数表、预期效果与真实编译源码的 DTO 列表。</returns>
    public static IReadOnlyList<ExampleMetadataDto> BuildMetadataDtos()
    {
        return All.Select(item => new ExampleMetadataDto
        {
            Id = item.Id,
            Category = item.Category.ToString(),
            CategoryDisplayName = item.CategoryDisplayName,
            Title = item.Title,
            ApiSignature = item.ApiSignature,
            Summary = item.Summary,
            ExpectedEffect = item.ExpectedEffect,
            InteractionMode = ResolveInteractionMode(item.Id),
            DefaultFileName = item.DefaultFileName,
            SourceFileDisplayName = item.SourceFileDisplayName,
            SourceCode = item.ReadSource(),
            Parameters = item.Parameters.Select(parameter => new ExampleParameterDto
            {
                Name = parameter.Name,
                DisplayName = parameter.DisplayName,
                TypeName = parameter.TypeName,
                Kind = parameter.Kind.ToString(),
                Required = parameter.Required,
                DefaultValue = parameter.DefaultValue,
                Description = parameter.Description,
                AllowedValues = parameter.AllowedValues,
                IsEditable = parameter.IsEditable
            }).ToArray()
        }).ToArray();
    }

    /// <summary>
    /// 根据示例 ID 判断前端应使用的交互模式（普通接口执行、嵌入式 WASM 设计器或需二次确认的打印）。
    /// </summary>
    /// <param name="exampleId">示例唯一标识。</param>
    /// <returns>前端交互模式字符串。</returns>
    private static string ResolveInteractionMode(string exampleId)
    {
        return exampleId switch
        {
            "web-designer" => "designer",
            "web-server-print" => "print",
            _ => "standard"
        };
    }

    /// <summary>
    /// 组装 Web 专属核心示例与全部跨平台离线示例。
    /// </summary>
    /// <returns>有序排列的完整示例集合。</returns>
    private static IReadOnlyList<ExampleDescriptor> BuildAll()
    {
        var items = new List<ExampleDescriptor>
        {
            new()
            {
                Id = "web-preview-html",
                Category = ExampleCategory.WebHost,
                Title = "预览示例报表（静态 HTML）",
                ApiSignature = "await report.LoadAsync(path) → await report.RenderAsync(RenderFormat.Html)",
                Summary = "在 ASP.NET Core 服务端加载模板并渲染为静态 HTML 字节，浏览器放入隔离沙箱 iframe 直接展示。",
                ExpectedEffect = "右侧实时预览区显示“Hello ArtsReport”页面，无需桌面窗口或浏览器插件。",
                DefaultFileName = "preview.html",
                SourceResourceName = "WebReportExamples.Source.cs",
                SourceFileDisplayName = "Web/Services/WebReportExamples.cs",
                SourceReader = () => WebReportExamples.ReadEmbeddedSource(nameof(WebReportExamples.RenderHtmlPreviewAsync)),
                Parameters = [],
                ExecuteAsync = async (_, token) =>
                {
                    RenderResult result = await WebReportExamples.RenderHtmlPreviewAsync(token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        $"已生成静态 HTML 预览（{result.Content.Length:N0} 字节）。",
                        "preview.html",
                        result.Content,
                        "已在下方预览区渲染静态 HTML。");
                }
            },
            new()
            {
                Id = "web-interactive-viewer",
                Category = ExampleCategory.WebHost,
                Title = "交互预览（目录树、全文搜索与缩放）",
                ApiSignature = "new WebReportPreviewService().PreviewAsync(document, new WebReportPreviewOptions { EnableInteractiveToolbar = true })",
                Summary = "使用 Viewer.Web 成品程序集生成自带分页、缩放、关键词搜索与可折叠大纲目录的零外部依赖查看器。",
                ExpectedEffect = "预览区显示“上海门店”“杭州门店”两页月报；试试搜索“杭州”或点击左侧目录树切换页面。",
                DefaultFileName = "viewer.html",
                SourceResourceName = "WebReportExamples.Source.cs",
                SourceFileDisplayName = "Web/Services/WebReportExamples.cs",
                SourceReader = () => WebReportExamples.ReadEmbeddedSource(nameof(WebReportExamples.RenderInteractiveViewerAsync)),
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "showOutlinePanel",
                        DisplayName = "显示目录大纲树",
                        TypeName = "bool",
                        Kind = ExampleParameterKind.Boolean,
                        DefaultValue = "true",
                        Description = "控制是否展示左侧可折叠书签目录面板。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "showSearch",
                        DisplayName = "启用全文搜索",
                        TypeName = "bool",
                        Kind = ExampleParameterKind.Boolean,
                        DefaultValue = "true",
                        Description = "控制工具栏是否显示跨页关键词检索输入框。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    bool outline = ExampleParameterReader.GetBool(args, "showOutlinePanel", true);
                    bool search = ExampleParameterReader.GetBool(args, "showSearch", true);
                    string html = await WebReportExamples.RenderInteractiveViewerAsync(outline, search, token).ConfigureAwait(false);
                    return new ExampleExecutionResult
                    {
                        Summary = "交互式 Web 查看器已生成：可直接在下方体验搜索“杭州”、缩放与目录跳转。",
                        DetailLog = $"配置：ShowOutlinePanel={outline}，ShowSearch={search}，HTML 长度={html.Length:N0} 字符。",
                        OutputFileName = "viewer.html",
                        ContentType = "text/html; charset=utf-8",
                        OutputBytes = Encoding.UTF8.GetBytes(html),
                        HtmlPreview = html,
                        IsInteractiveViewer = true
                    };
                }
            },
            new()
            {
                Id = "web-export-pdf",
                Category = ExampleCategory.WebHost,
                Title = "服务端生成并下载 PDF",
                ApiSignature = "await report.RenderAsync(RenderFormat.Pdf) → Results.File(bytes, \"application/pdf\", \"report.pdf\")",
                Summary = "在服务端将模板直接渲染为 PDF 二进制流，支持自定义标题参数并返回可供浏览器下载的文件。",
                ExpectedEffect = "生成 report.pdf，点击结果区下载按钮即可保存并在本地阅读器查看。",
                DefaultFileName = "report.pdf",
                SourceResourceName = "WebReportExamples.Source.cs",
                SourceFileDisplayName = "Web/Services/WebReportExamples.cs",
                SourceReader = () => WebReportExamples.ReadEmbeddedSource(nameof(WebReportExamples.ExportPdfAsync)),
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "caption",
                        DisplayName = "PDF 标题参数",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        Required = false,
                        DefaultValue = "ArtsReport · Web 导出 PDF",
                        Description = "覆盖模板默认标题；留空则保留模板内的默认标题。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    string caption = ExampleParameterReader.GetString(args, "caption", "ArtsReport · Web 导出 PDF", allowEmpty: true);
                    RenderResult result = await WebReportExamples.ExportPdfAsync(caption, token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        $"已生成 PDF（{result.Content.Length:N0} 字节），可点击“下载产物”保存。",
                        "report.pdf",
                        result.Content);
                }
            },
            new()
            {
                Id = "web-designer",
                Category = ExampleCategory.WebHost,
                Title = "在线 WASM 报表设计器（编辑并回写服务端）",
                ApiSignature = "POST /api/design → artsReportHost.open(...) → artsReportHost.enableSaving(...) → POST /api/save",
                Summary = "在浏览器内嵌加载唯一一套 WASM 设计器编辑模板；点击设计器“保存”时先通过服务端严格校验再原子落盘至 ReportTemp。",
                ExpectedEffect = "下方展开完整 WASM 报表设计器；保存后会返回服务端落盘路径，下次打开自动继续编辑同一模板编号。",
                SourceResourceName = "WebReportExamples.Source.cs",
                SourceFileDisplayName = "Web/Services/WebReportExamples.cs",
                SourceReader = () => WebReportExamples.ReadEmbeddedSource(nameof(WebReportExamples.SaveTemplateCopyAsync)),
                Parameters = [],
                ExecuteAsync = async (_, token) =>
                {
                    (string id, string path) = await WebReportExamples.SaveTemplateCopyAsync(cancellationToken: token).ConfigureAwait(false);
                    return new ExampleExecutionResult
                    {
                        Summary = $"已在服务端准备好可编辑模板（编号 {id}）。",
                        DetailLog = $"服务端存储路径：{path}",
                        SavedFilePath = path
                    };
                }
            },
            new()
            {
                Id = "web-bind-object-data",
                Category = ExampleCategory.WebHost,
                Title = "绑定对象数据（显式字段投影）",
                ApiSignature = "report.RegisterData(\"Items\", rows, row => new Dictionary<string, object?> { ... })",
                Summary = "按模板数据源名 Items 绑定 C# 对象集合，显式映射字段字典并由调用方计算金额，避免反射暴露未知属性。",
                ExpectedEffect = "实时 HTML 预览区显示您填写的商品名称、数量、单价以及自动算出的总金额。",
                DefaultFileName = "data-preview.html",
                SourceResourceName = "WebReportExamples.Source.cs",
                SourceFileDisplayName = "Web/Services/WebReportExamples.cs",
                SourceReader = () => WebReportExamples.ReadEmbeddedSource(nameof(WebReportExamples.BindObjectDataAndRenderHtmlAsync)),
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "productName",
                        DisplayName = "商品名称",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        DefaultValue = "Web 示例商品",
                        Description = "映射到模板字段 [Fields.Name] 的商品名称。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "quantity",
                        DisplayName = "商品数量",
                        TypeName = "int",
                        Kind = ExampleParameterKind.Integer,
                        DefaultValue = "2",
                        Description = "映射到模板字段 [Fields.Quantity] 的数量（1～9999）。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "unitPrice",
                        DisplayName = "商品单价（元）",
                        TypeName = "decimal",
                        Kind = ExampleParameterKind.Decimal,
                        DefaultValue = "100",
                        Description = "映射到模板字段 [Fields.Price] 的单价，系统自动计算 Amount = Quantity * Price。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    string name = ExampleParameterReader.GetString(args, "productName", "Web 示例商品");
                    int qty = ExampleParameterReader.GetInt(args, "quantity", 2, 1, 9999);
                    decimal price = ExampleParameterReader.GetDecimal(args, "unitPrice", 100m, 0m, 1000000m);
                    RenderResult result = await WebReportExamples.BindObjectDataAndRenderHtmlAsync(name, qty, price, token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        $"已绑定商品“{name}”（{qty} × {price} = {qty * price} 元）并渲染 HTML。",
                        "data-preview.html",
                        result.Content);
                }
            },
            new()
            {
                Id = "web-set-parameter",
                Category = ExampleCategory.WebHost,
                Title = "传入运行时标题参数（SetParameter）",
                ApiSignature = "report.SetParameter(\"Caption\", caption)",
                Summary = "向模板参数 Parameters.Caption 注入运行时动态标题，验证参数替换不会污染原模板文件。",
                ExpectedEffect = "HTML 预览区立即显示您输入的最新标题文案。",
                DefaultFileName = "parameter-preview.html",
                SourceResourceName = "WebReportExamples.Source.cs",
                SourceFileDisplayName = "Web/Services/WebReportExamples.cs",
                SourceReader = () => WebReportExamples.ReadEmbeddedSource(nameof(WebReportExamples.SetCaptionParameterAndRenderHtmlAsync)),
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "caption",
                        DisplayName = "Caption 标题参数",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        DefaultValue = "由 Web 演示台传入的标题",
                        Description = "对应模板表达式 [Parameters.Caption] 的运行时值。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    string caption = ExampleParameterReader.GetString(args, "caption", "由 Web 演示台传入的标题");
                    RenderResult result = await WebReportExamples.SetCaptionParameterAndRenderHtmlAsync(caption, token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        $"已注入参数 Caption = “{caption}” 并渲染 HTML。",
                        "parameter-preview.html",
                        result.Content);
                }
            },
            new()
            {
                Id = "web-trusted-script",
                Category = ExampleCategory.WebHost,
                Title = "执行服务端可信 C# 脚本",
                ApiSignature = "await report.ExecuteScriptAsync(\"Parameters.Set(...)\")",
                Summary = "在服务端执行开发者写定的可信 C# 代码片段（基于 Roslyn Scripting）并读取回写后的参数值。",
                ExpectedEffect = "结果日志返回 Caption = 脚本计算结果：5（严禁在生产环境执行不可信用户输入）。",
                SourceResourceName = "WebReportExamples.Source.cs",
                SourceFileDisplayName = "Web/Services/WebReportExamples.cs",
                SourceReader = () => WebReportExamples.ReadEmbeddedSource(nameof(WebReportExamples.ExecuteTrustedScriptAsync)),
                Parameters = [],
                ExecuteAsync = async (_, token) =>
                {
                    string output = await WebReportExamples.ExecuteTrustedScriptAsync(token).ConfigureAwait(false);
                    return new ExampleExecutionResult
                    {
                        Summary = "可信 C# 脚本执行完成。",
                        DetailLog = output
                    };
                }
            },
            new()
            {
                Id = "web-create-load-save",
                Category = ExampleCategory.WebHost,
                Title = "创建 Report、加载模板与另存安全副本",
                ApiSignature = "using var report = new Report(); await report.LoadAsync(...); await report.SaveAsync(...);",
                Summary = "完整演示单次 HTTP 请求中创建独立报表对象、从受控目录加载模板，以及原子保存副本到服务端 ReportTemp。",
                ExpectedEffect = "返回加载的模板元信息及服务端 ReportTemp 中新创建的模板编号和绝对路径。",
                SourceResourceName = "WebReportExamples.Source.cs",
                SourceFileDisplayName = "Web/Services/WebReportExamples.cs",
                SourceReader = () => WebReportExamples.ReadEmbeddedSource(nameof(WebReportExamples.SaveTemplateCopyAsync)),
                Parameters = [],
                ExecuteAsync = async (_, token) =>
                {
                    string created = WebReportExamples.CreateReportInstance();
                    string loaded = await WebReportExamples.LoadTemplateAsync(token).ConfigureAwait(false);
                    (string id, string path) = await WebReportExamples.SaveTemplateCopyAsync(cancellationToken: token).ConfigureAwait(false);
                    return new ExampleExecutionResult
                    {
                        Summary = $"已完成创建、加载并保存副本（模板编号：{id}）。",
                        DetailLog = $"{created}\n{loaded}\n副本路径：{path}",
                        SavedFilePath = path
                    };
                }
            },
            new()
            {
                Id = "web-server-printers",
                Category = ExampleCategory.WebHost,
                Title = "查询 Web 服务端打印队列",
                ApiSignature = "await report.GetPrintersAsync(cancellationToken)",
                Summary = "枚举 Web 服务器所在操作系统登记的打印队列列表（无需加载模板，不查询浏览器客户端本机设备）。",
                ExpectedEffect = "在结果日志中列出服务端发现的打印队列名称（发现队列不代表物理设备在线）。",
                SourceResourceName = "WebReportExamples.Source.cs",
                SourceFileDisplayName = "Web/Services/WebReportExamples.cs",
                SourceReader = () => WebReportExamples.ReadEmbeddedSource(nameof(WebReportExamples.GetServerPrintersAsync)),
                Parameters = [],
                ExecuteAsync = async (_, token) =>
                {
                    IReadOnlyList<string> printers = await WebReportExamples.GetServerPrintersAsync(token).ConfigureAwait(false);
                    string detail = printers.Count == 0
                        ? "当前服务端未发现任何系统打印队列。"
                        : string.Join(Environment.NewLine, printers.Select((name, index) => $"{index + 1}. {name}"));
                    return new ExampleExecutionResult
                    {
                        Summary = $"服务端共发现 {printers.Count} 个打印队列。",
                        DetailLog = detail
                    };
                }
            },
            new()
            {
                Id = "web-server-print",
                Category = ExampleCategory.WebHost,
                Title = "向服务端默认打印机提交打印（需确认）",
                ApiSignature = "await report.PrintAsync(new PrintOptions { PrinterName = null, Copies = 1 })",
                Summary = "经用户在浏览器明确二次确认后，向 Web 服务器所在主机的默认打印队列提交打印作业。",
                ExpectedEffect = "弹窗确认后才发送请求；打印返回服务端真实受理消息（取消确认则不会发出任何 HTTP 请求）。",
                SourceResourceName = "WebReportExamples.Source.cs",
                SourceFileDisplayName = "Web/Services/WebReportExamples.cs",
                SourceReader = () => WebReportExamples.ReadEmbeddedSource(nameof(WebReportExamples.PrintOnServerDefaultQueueAsync)),
                Parameters = [],
                ExecuteAsync = async (_, token) =>
                {
                    var result = await WebReportExamples.PrintOnServerDefaultQueueAsync(1, token).ConfigureAwait(false);
                    return new ExampleExecutionResult
                    {
                        Summary = result.Success ? "打印作业已提交至服务端默认队列。" : "打印作业未被服务端受理。",
                        DetailLog = result.Message
                    };
                }
            }
        };

        items.AddRange(ExampleCatalog.CoreExamples);
        return items;
    }
}
