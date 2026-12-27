using System.Text;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Printing.Core;
using ArtsReport.Rendering;
using ArtsReport.Viewer.Web;

namespace Demo.Web.Services;

/// <summary>
/// Web 服务端核心报表 API 调用示例集。
/// 每个方法均使用独立 <see cref="Report"/> 实例且不依赖前端或演示框架，可直接复制到任意 ASP.NET Core Controller 或 Minimal API 中使用。
/// </summary>
public static class WebReportExamples
{
    private static string HelloTemplatePath => Path.Combine(AppContext.BaseDirectory, "templates", "hello.artsreport.json");

    private static string DataTemplatePath => Path.Combine(AppContext.BaseDirectory, "templates", "data.artsreport.json");

    /// <summary>
    /// 演示最小初始化：创建并释放一个独立的进程内 <see cref="Report"/> 实例（每次 HTTP 请求独立创建，禁止跨请求共享）。
    /// </summary>
    /// <returns>表示对象创建与释放成功的状态说明文本。</returns>
    public static string CreateReportInstance()
    {
        // using 语句确保本次请求结束时立即释放临时目录与内部状态。
        using var report = new Report();
        return "独立 Report 实例创建并释放成功（每次 HTTP 请求应使用独立实例）。";
    }

    /// <summary>
    /// 从服务端受控目录加载模板文件并返回模板文档元数据（绝不直接接受客户端传入的任意磁盘路径）。
    /// </summary>
    /// <param name="cancellationToken">HTTP 请求取消令牌。</param>
    /// <returns>已加载模板的名称、页面数与参数数量摘要。</returns>
    public static async Task<string> LoadTemplateAsync(CancellationToken cancellationToken = default)
    {
        using var report = new Report();

        // LoadAsync 根据文件扩展名自动识别 JSON / XML / FRX 格式，并在默认严格模式下校验模板合法性。
        await report.LoadAsync(HelloTemplatePath, cancellationToken).ConfigureAwait(false);

        return $"已加载模板：{report.Document.Name}（页数：{report.Document.Pages.Count}，参数数：{report.Document.Parameters.Count}）";
    }

    /// <summary>
    /// 加载示例模板并将副本原子保存到服务端 <c>ReportTemp</c> 目录（实际路径由服务端生成）。
    /// </summary>
    /// <param name="templateId">服务端签发的模板编号；为空时自动分配新编号。</param>
    /// <param name="content">可选模板 JSON 正文；为空时使用随程序部署的示例模板。</param>
    /// <param name="cancellationToken">HTTP 请求取消令牌。</param>
    /// <returns>服务端分配的模板编号与真实保存路径。</returns>
    public static async Task<(string TemplateId, string SavedPath)> SaveTemplateCopyAsync(
        string? templateId = null,
        string? content = null,
        CancellationToken cancellationToken = default)
    {
        string validatedId = TemplateIdValidator.ResolveOrCreate(templateId);
        string targetPath = TemplateIdValidator.GetStoragePath(validatedId);

        if (!string.IsNullOrWhiteSpace(templateId) && !File.Exists(targetPath))
        {
            throw new FileNotFoundException("指定的模板编号在服务端不存在。", targetPath);
        }

        using var report = new Report();
        if (string.IsNullOrWhiteSpace(content))
        {
            await report.LoadAsync(HelloTemplatePath, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            // 先经过引擎严格解析校验，拒绝非法 JSON/结构，防止损坏已有模板文件。
            await report.LoadContentAsync(content, "report.artsreport.json", cancellationToken).ConfigureAwait(false);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        await report.SaveAsync(targetPath, cancellationToken).ConfigureAwait(false);
        return (validatedId, targetPath);
    }

    /// <summary>
    /// 绑定业务对象集合到模板数据源 <c>Items</c>，并渲染为可在浏览器直接展示的 HTML 字节。
    /// </summary>
    /// <param name="productName">示例商品名称。</param>
    /// <param name="quantity">购买数量。</param>
    /// <param name="unitPrice">商品单价（元）。</param>
    /// <param name="cancellationToken">HTTP 请求取消令牌。</param>
    /// <returns>渲染结果（包含 HTML 字节与 MIME 类型）。</returns>
    public static async Task<RenderResult> BindObjectDataAndRenderHtmlAsync(
        string productName = "Web 示例商品",
        int quantity = 2,
        decimal unitPrice = 100m,
        CancellationToken cancellationToken = default)
    {
        using var report = new Report();
        await report.LoadAsync(DataTemplatePath, cancellationToken).ConfigureAwait(false);

        // 显式投影业务对象字段：Items 对应模板数据源名，字典键对应模板字段名，避免反射暴露敏感属性。
        var rows = new[]
        {
            new { Name = productName, Quantity = quantity, Price = unitPrice }
        };

        report.RegisterData("Items", rows, row => new Dictionary<string, object?>
        {
            ["Name"] = row.Name,
            ["Quantity"] = row.Quantity,
            ["Price"] = row.Price,
            ["Amount"] = row.Quantity * row.Price
        });

        return await report.RenderAsync(RenderFormat.Html, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 设置模板运行时参数 <c>Caption</c> 并渲染为 HTML，验证参数不会改写原模板文件。
    /// </summary>
    /// <param name="caption">要传入模板 <c>Parameters.Caption</c> 的标题文案。</param>
    /// <param name="cancellationToken">HTTP 请求取消令牌。</param>
    /// <returns>渲染后的 HTML 结果。</returns>
    public static async Task<RenderResult> SetCaptionParameterAndRenderHtmlAsync(
        string caption = "由 Web 演示台传入的标题",
        CancellationToken cancellationToken = default)
    {
        using var report = new Report();
        await report.LoadAsync(HelloTemplatePath, cancellationToken).ConfigureAwait(false);

        // SetParameter 仅作用于本次报表实例，不改变磁盘上的模板默认值。
        report.SetParameter("Caption", caption);

        return await report.RenderAsync(RenderFormat.Html, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 执行开发者在服务端写定的可信 C# 脚本并读取计算后的参数结果（严禁直接执行网页提交的未受控代码）。
    /// </summary>
    /// <param name="cancellationToken">HTTP 请求取消令牌。</param>
    /// <returns>脚本执行后的 <c>Caption</c> 参数值文本。</returns>
    public static async Task<string> ExecuteTrustedScriptAsync(CancellationToken cancellationToken = default)
    {
        using var report = new Report();
        await report.LoadAsync(HelloTemplatePath, cancellationToken).ConfigureAwait(false);

        // 只执行后端开发人员写定的可信脚本正文；Roslyn Scripting 不是不可信代码的隔离沙箱。
        const string trustedScript = "Parameters.Set(\"Caption\", \"脚本计算结果：\" + (2 + 3));";
        await report.ExecuteScriptAsync(trustedScript, cancellationToken).ConfigureAwait(false);

        return $"Caption = {report.GetParameterValue("Caption")}";
    }

    /// <summary>
    /// 加载示例模板并导出 PDF 字节，适合在 ASP.NET Core 中通过 <c>Results.File</c> 直接供浏览器下载。
    /// </summary>
    /// <param name="caption">可选自定义标题；为空时保留模板默认标题。</param>
    /// <param name="cancellationToken">HTTP 请求取消令牌。</param>
    /// <returns>PDF 渲染结果（字节内容与 <c>application/pdf</c> 类型）。</returns>
    public static async Task<RenderResult> ExportPdfAsync(
        string? caption = null,
        CancellationToken cancellationToken = default)
    {
        using var report = new Report();
        await report.LoadAsync(HelloTemplatePath, cancellationToken).ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(caption))
        {
            report.SetParameter("Caption", caption);
        }

        return await report.RenderAsync(RenderFormat.Pdf, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 加载示例模板并渲染为标准静态 HTML 预览（无需桌面窗口适配器或浏览器插件）。
    /// </summary>
    /// <param name="cancellationToken">HTTP 请求取消令牌。</param>
    /// <returns>静态 HTML 渲染结果。</returns>
    public static async Task<RenderResult> RenderHtmlPreviewAsync(CancellationToken cancellationToken = default)
    {
        using var report = new Report();
        await report.LoadAsync(HelloTemplatePath, cancellationToken).ConfigureAwait(false);
        return await report.RenderAsync(RenderFormat.Html, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 使用 <see cref="WebReportPreviewService"/> 生成带分页、缩放、全文搜索与侧边目录大纲树的零依赖交互查看器 HTML。
    /// </summary>
    /// <param name="showOutlinePanel">是否默认启用左侧可折叠书签目录树。</param>
    /// <param name="showSearch">是否启用跨页面全文关键词搜索与高亮。</param>
    /// <param name="cancellationToken">HTTP 请求取消令牌。</param>
    /// <returns>包含交互工具栏的完整 HTML 文本。</returns>
    public static async Task<string> RenderInteractiveViewerAsync(
        bool showOutlinePanel = true,
        bool showSearch = true,
        CancellationToken cancellationToken = default)
    {
        // 第 1 步：构造两页门店销售月报，并为每页设置 Bookmark 和 OutlineExpression 以生成目录树。
        var document = new ReportDocument { Name = "门店销售月报" };

        foreach (string store in new[] { "上海门店", "杭州门店" })
        {
            var title = new TextObject
            {
                Name = store,
                Text = $"{store} · 销售月报",
                FontSize = 18,
                Width = 160,
                Height = 15,
                Bookmark = store,
                OutlineExpression = store
            };

            document.Pages.Add(new ReportPage
            {
                Name = store,
                Bands =
                [
                    new ReportBand
                    {
                        Name = $"{store}_TitleBand",
                        Kind = ReportBandKind.ReportTitle,
                        Height = 20,
                        Components = [title]
                    }
                ]
            });
        }

        // 第 2 步：配置 WebReportPreviewOptions，仅对服务端受控文档启用交互工具栏。
        var previewService = new WebReportPreviewService();
        var options = new WebReportPreviewOptions
        {
            EnableInteractiveToolbar = true,
            ShowOutlinePanel = showOutlinePanel,
            ShowSearch = showSearch,
            ShowZoom = true,
            ShowPrintButton = false,
            EvaluateExpression = (expression, _) => expression
        };

        var preview = await previewService.PreviewAsync(document, options, cancellationToken).ConfigureAwait(false);
        return preview.Html;
    }

    /// <summary>
    /// 查询当前 Web 服务器所在主机的系统打印队列列表（注意：查询的是服务端设备，而非访问网页的客户端打印机）。
    /// </summary>
    /// <param name="cancellationToken">HTTP 请求取消令牌。</param>
    /// <returns>服务端已登记的打印队列名称列表。</returns>
    public static async Task<IReadOnlyList<string>> GetServerPrintersAsync(CancellationToken cancellationToken = default)
    {
        using var report = new Report();
        IReadOnlyList<PrinterInfo> printers = await report.GetPrintersAsync(cancellationToken).ConfigureAwait(false);
        return printers.Select(printer => printer.Name).ToArray();
    }

    /// <summary>
    /// 在用户明确确认后，向 Web 服务器所在机器的默认打印队列提交一份示例报表。
    /// </summary>
    /// <param name="copies">打印份数（默认 1 份）。</param>
    /// <param name="cancellationToken">HTTP 请求取消令牌。</param>
    /// <returns>打印引擎返回的真实受理结果。</returns>
    public static async Task<PrintResult> PrintOnServerDefaultQueueAsync(
        int copies = 1,
        CancellationToken cancellationToken = default)
    {
        using var report = new Report();
        await report.LoadAsync(HelloTemplatePath, cancellationToken).ConfigureAwait(false);

        // PrinterName 为 null 表示服务端系统默认打印队列；返回成功仅表示系统已受理作业。
        var options = new PrintOptions
        {
            PrinterName = null,
            Copies = copies
        };

        return await report.PrintAsync(options, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 从当前程序集的嵌入资源读取 <c>WebReportExamples.cs</c> 真实源码正文，确保前端展示代码与服务端运行代码完全一致。
    /// </summary>
    /// <param name="methodName">可选方法名；指定时仅截取对应完整方法及中文 XML 注释，否则返回整个类源码。</param>
    /// <returns>格式化后的 C# 源码文本。</returns>
    public static string ReadEmbeddedSource(string? methodName = null)
    {
        using Stream stream = typeof(WebReportExamples).Assembly
            .GetManifestResourceStream("WebReportExamples.Source.cs")
            ?? throw new InvalidOperationException("缺少嵌入的 WebReportExamples.Source.cs 源码资源。");

        using var reader = new StreamReader(stream, Encoding.UTF8);
        string fullSource = reader.ReadToEnd().ReplaceLineEndings("\n");

        if (string.IsNullOrWhiteSpace(methodName))
        {
            return fullSource;
        }

        string[] lines = fullSource.Split('\n');
        int signatureIndex = Array.FindIndex(lines, line =>
            line.Contains($" {methodName}(", StringComparison.Ordinal)
            && line.TrimStart().StartsWith("public static", StringComparison.Ordinal));

        if (signatureIndex < 0)
        {
            return fullSource;
        }

        // 向上回溯包含该方法完整的中文 XML 注释块。
        int startIndex = signatureIndex;
        while (startIndex > 0 && lines[startIndex - 1].TrimStart().StartsWith("///", StringComparison.Ordinal))
        {
            startIndex--;
        }

        int endIndex = Array.FindIndex(lines, signatureIndex, line => line == "    }");
        if (endIndex < signatureIndex)
        {
            return fullSource;
        }

        string imports = string.Join('\n', lines.Where(line => line.StartsWith("using ", StringComparison.Ordinal)));
        string methodBody = string.Join('\n', lines[startIndex..(endIndex + 1)]);
        return $"{imports}\n\n{methodBody}";
    }
}
