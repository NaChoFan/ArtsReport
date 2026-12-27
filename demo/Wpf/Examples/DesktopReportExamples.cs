using System.IO;
using System.Text;
using ArtsReport.Printing.Core;
using ArtsReport.Rendering;
using Report = ArtsReport.Wpf.Report;

namespace Demo.Wpf.Examples;

/// <summary>
/// WPF 桌面端核心报表 API 调用示例集。
/// 每个方法都直接调用 <see cref="Report"/> 产品 DLL，不含任何界面控件或 ViewModel 代码，可直接复制到业务窗口命令或事件中复用。
/// </summary>
public static class DesktopReportExamples
{
    private static string HelloTemplatePath => Path.Combine(AppContext.BaseDirectory, "templates", "hello.artsreport.json");

    private static string DataTemplatePath => Path.Combine(AppContext.BaseDirectory, "templates", "data.artsreport.json");

    private static string SalesTemplatePath => Path.Combine(AppContext.BaseDirectory, "templates", "sales.artsreport.json");

    /// <summary>
    /// 加载示例模板并在 WPF UI 线程中打开产品自带的原生分页预览窗口。
    /// </summary>
    /// <param name="caption">传入模板 <c>Parameters.Caption</c> 的标题文本。</param>
    /// <param name="cancellationToken">窗口关闭时用于取消预览的令牌。</param>
    /// <returns>预览关闭后的状态说明。</returns>
    public static async Task<string> PreviewReportAsync(
        string caption = "WPF 原生预览示例",
        CancellationToken cancellationToken = default)
    {
        using var report = new Report();

        // 第 1 步：加载本地模板并设置运行时标题参数。
        await report.LoadAsync(HelloTemplatePath, cancellationToken);
        report.SetParameter("Caption", caption);

        // 第 2 步：在 WPF UI 线程调用 ShowAsync，弹出产品内置原生分页预览窗（无需 WebView2）。
        await report.ShowAsync(cancellationToken);
        return "原生分页预览窗口已关闭。";
    }

    /// <summary>
    /// 先通过 <c>PrepareAsync</c> 排版生成多页快照，再调用 <c>ShowPreparedAsync</c> 复用快照预览（翻页无需重查数据）。
    /// </summary>
    /// <param name="rowCount">生成的示例明细条数（默认 48 条，自动跨页）。</param>
    /// <param name="caption">单据主标题。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>包含总页数信息的预览结果摘要。</returns>
    public static async Task<string> PreviewPreparedSalesAsync(
        int rowCount = 48,
        string caption = "销售明细 · 分页快照预览",
        CancellationToken cancellationToken = default)
    {
        using var report = new Report();
        await report.LoadAsync(SalesTemplatePath, cancellationToken);

        report.SetParameter("Caption", $"{caption}（共 {rowCount} 条）");

        var rows = Enumerable.Range(1, rowCount).Select(index => new
        {
            Name = $"商品 {index:D2}",
            Quantity = index,
            Price = 5m,
            Amount = index * 5m
        });
        report.RegisterData(rows, "Items");

        // 第 1 步：PrepareAsync 完成数据解析与分页，返回只读页面快照。
        var layout = await report.PrepareAsync(cancellationToken);

        // 第 2 步：ShowPreparedAsync 直接消费上述快照进行原生分页预览。
        await report.ShowPreparedAsync(cancellationToken);
        return $"已完成 {layout.Pages.Count} 页快照预览（共 {rowCount} 条明细）。";
    }

    /// <summary>
    /// 加载模板并导出 PDF 字节，写入用户选定的本地文件路径。
    /// </summary>
    /// <param name="outputPath">用户通过保存对话框选定的 PDF 绝对路径。</param>
    /// <param name="caption">报表标题参数。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>写入完成的 PDF 字节长度。</returns>
    public static async Task<int> ExportPdfToFileAsync(
        string outputPath,
        string caption = "WPF 导出 PDF 示例",
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        using var report = new Report();
        await report.LoadAsync(HelloTemplatePath, cancellationToken);
        report.SetParameter("Caption", caption);

        // RenderAsync 直接返回内存中的 PDF 字节，调用方决定保存路径。
        RenderResult result = await report.RenderAsync(RenderFormat.Pdf, cancellationToken);
        await File.WriteAllBytesAsync(outputPath, result.Content, cancellationToken);
        return result.Content.Length;
    }

    /// <summary>
    /// 直接打开产品内置 WASM 报表设计器新建空白模板；点击设计器保存时会原子落盘至程序目录 <c>ReportTemp</c>。
    /// </summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>保存后的模板绝对路径；若未保存即关闭设计器则返回 <see langword="null"/>。</returns>
    public static async Task<string?> DesignBlankTemplateAsync(CancellationToken cancellationToken = default)
    {
        using var report = new Report();

        // 无需先调用 LoadAsync：产品设计器会自动创建标准空白模板草稿。
        await report.DesignAsync(cancellationToken);
        return report.FileName;
    }

    /// <summary>
    /// 从内存加载模板并注入脱敏临时预览样本，在设计器里按 F5 即可看排版效果且不会把业务数据写回模板文件。
    /// </summary>
    /// <param name="sampleItemName">样本商品名称。</param>
    /// <param name="sampleQuantity">样本数量。</param>
    /// <param name="samplePrice">样本单价（元）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>设计器保存后的文件路径；未保存则返回 <see langword="null"/>。</returns>
    public static async Task<string?> DesignWithSampleDataAsync(
        string sampleItemName = "脱敏样本商品",
        int sampleQuantity = 2,
        decimal samplePrice = 15m,
        CancellationToken cancellationToken = default)
    {
        using var report = new Report();

        // 从内存文本加载而非直接传原文件路径，避免演示保存覆盖随程序附带的只读示例模板。
        string templateJson = await File.ReadAllTextAsync(DataTemplatePath, cancellationToken);
        await report.LoadContentAsync(templateJson, "items.artsreport.json", cancellationToken);

        decimal amount = sampleQuantity * samplePrice;
        string samplePayload = System.Text.Json.JsonSerializer.Serialize(new
        {
            version = 1,
            dataSources = new Dictionary<string, object[]>
            {
                ["Items"] =
                [
                    new
                    {
                        Name = sampleItemName,
                        Quantity = sampleQuantity,
                        Price = samplePrice,
                        Amount = amount
                    }
                ]
            }
        });

        // 临时预览数据仅用于设计器编辑期预览，保存模板时不会写入模板文件。
        await report.SetDesignerPreviewDataAsync(samplePayload, cancellationToken);
        await report.DesignAsync(cancellationToken);
        return report.FileName;
    }

    /// <summary>
    /// 加载用户选定的已有模板并打开设计器编辑；在设计器内保存时会自动回写原路径并保持原格式（JSON/XML/FRX）。
    /// </summary>
    /// <param name="templatePath">本地已有模板文件的绝对路径。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>最终模板路径。</returns>
    public static async Task<string?> EditExistingTemplateAsync(
        string templatePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(templatePath);

        using var report = new Report();

        // LoadAsync 会记住原文件路径与格式；设计器点击“保存”即原子写回原路径。
        await report.LoadAsync(templatePath, cancellationToken);
        await report.DesignAsync(cancellationToken);
        return report.FileName;
    }

    /// <summary>
    /// 演示最小 DLL 调用：创建独立 <see cref="Report"/> 实例并加载模板文件，返回文档元数据。
    /// </summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>包含模板名称、页数与参数数的摘要文本。</returns>
    public static async Task<string> CreateAndLoadTemplateAsync(CancellationToken cancellationToken = default)
    {
        using var report = new Report();
        await report.LoadAsync(HelloTemplatePath, cancellationToken);

        return $"报表对象创建成功。\n已加载模板：{report.Document.Name}\n页面数：{report.Document.Pages.Count}\n参数数：{report.Document.Parameters.Count}";
    }

    /// <summary>
    /// 加载入门模板并将可编辑副本保存到程序目录下的 <c>ReportTemp</c> 文件夹。
    /// </summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>保存成功的副本文件绝对路径。</returns>
    public static async Task<string> SaveTemplateCopyAsync(CancellationToken cancellationToken = default)
    {
        using var report = new Report();
        await report.LoadAsync(HelloTemplatePath, cancellationToken);

        string folder = Path.Combine(AppContext.BaseDirectory, "ReportTemp");
        Directory.CreateDirectory(folder);
        string targetPath = Path.Combine(folder, $"Copy-{Guid.NewGuid():N}.artsreport.json");

        // SaveAsync 根据扩展名自动选择 JSON / XML / FRX 序列化器。
        await report.SaveAsync(targetPath, cancellationToken);
        return targetPath;
    }

    /// <summary>
    /// 按模板数据源名 <c>Items</c> 绑定 C# 对象集合并显式映射字段字典，以 CSV 文本输出便于核对字段值。
    /// </summary>
    /// <param name="productName">示例商品名称。</param>
    /// <param name="quantity">商品数量。</param>
    /// <param name="unitPrice">商品单价（元）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>渲染后的 CSV 明细文本。</returns>
    public static async Task<string> BindObjectDataAsync(
        string productName = "WPF 示例商品",
        int quantity = 2,
        decimal unitPrice = 100m,
        CancellationToken cancellationToken = default)
    {
        using var report = new Report();
        await report.LoadAsync(DataTemplatePath, cancellationToken);

        var rows = new[]
        {
            new { Name = productName, Quantity = quantity, Price = unitPrice }
        };

        // 显式字段投影：第一个参数 Items 匹配模板数据源名，字典键匹配模板字段。
        report.RegisterData("Items", rows, row => new Dictionary<string, object?>
        {
            ["Name"] = row.Name,
            ["Quantity"] = row.Quantity,
            ["Price"] = row.Price,
            ["Amount"] = row.Quantity * row.Price
        });

        RenderResult result = await report.RenderAsync(RenderFormat.Csv, cancellationToken);
        return Encoding.UTF8.GetString(result.Content).TrimStart('\uFEFF').TrimEnd();
    }

    /// <summary>
    /// 传入运行时标题参数 <c>Caption</c> 并渲染为 CSV 文本核对结果。
    /// </summary>
    /// <param name="caption">覆盖模板默认值的标题文案。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>渲染后的 CSV 核对文本。</returns>
    public static async Task<string> SetParameterAsync(
        string caption = "由 WPF 演示台传入的标题",
        CancellationToken cancellationToken = default)
    {
        using var report = new Report();
        await report.LoadAsync(HelloTemplatePath, cancellationToken);

        report.SetParameter("Caption", caption);

        RenderResult result = await report.RenderAsync(RenderFormat.Csv, cancellationToken);
        return Encoding.UTF8.GetString(result.Content).TrimStart('\uFEFF').TrimEnd();
    }

    /// <summary>
    /// 执行开发者写定的可信 C# 脚本片段，并读取脚本回写的参数值。
    /// </summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>脚本计算后的 <c>Caption</c> 参数结果。</returns>
    public static async Task<string> ExecuteTrustedScriptAsync(CancellationToken cancellationToken = default)
    {
        using var report = new Report();
        await report.LoadAsync(HelloTemplatePath, cancellationToken);

        await report.ExecuteScriptAsync(
            "Parameters.Set(\"Caption\", \"脚本计算结果：\" + (2 + 3));",
            cancellationToken);

        return $"Caption = {report.GetParameterValue("Caption")}";
    }

    /// <summary>
    /// 枚举当前操作系统的打印队列列表（无需加载模板，发现队列不代表物理打印机在线）。
    /// </summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>系统打印队列名称集合。</returns>
    public static async Task<IReadOnlyList<string>> GetPrintersAsync(CancellationToken cancellationToken = default)
    {
        using var report = new Report();
        IReadOnlyList<PrinterInfo> printers = await report.GetPrintersAsync(cancellationToken);
        return printers.Select(printer => printer.Name).ToArray();
    }

    /// <summary>
    /// 向系统默认打印队列提交示例报表（调用前应由宿主向用户二次确认）。
    /// </summary>
    /// <param name="copies">打印份数（默认 1 份）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>打印后端返回的真实受理结果。</returns>
    public static async Task<PrintResult> PrintToDefaultQueueAsync(
        int copies = 1,
        CancellationToken cancellationToken = default)
    {
        using var report = new Report();
        await report.LoadAsync(HelloTemplatePath, cancellationToken);

        var options = new PrintOptions
        {
            PrinterName = null,
            Copies = copies
        };

        return await report.PrintAsync(options, cancellationToken);
    }

    /// <summary>
    /// 从程序集嵌入资源读取指定示例方法的真实源码及完整中文 XML 注释，确保展示代码与编译代码一致。
    /// </summary>
    /// <param name="methodName">目标公开静态方法名称。</param>
    /// <returns>包含 using 导入与完整方法体的可复制 C# 代码。</returns>
    public static string ReadMethodSource(string methodName)
    {
        using Stream stream = typeof(DesktopReportExamples).Assembly
            .GetManifestResourceStream("DesktopReportExamples.Source.cs")
            ?? throw new InvalidOperationException("未找到嵌入的 DesktopReportExamples.Source.cs 资源。");

        using var reader = new StreamReader(stream, Encoding.UTF8);
        string fullSource = reader.ReadToEnd().ReplaceLineEndings("\n");
        string[] lines = fullSource.Split('\n');

        int signatureIndex = Array.FindIndex(lines, line =>
            line.Contains($" {methodName}(", StringComparison.Ordinal)
            && line.TrimStart().StartsWith("public static", StringComparison.Ordinal));

        if (signatureIndex < 0)
        {
            return fullSource;
        }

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
        string body = string.Join('\n', lines[startIndex..(endIndex + 1)]);
        return $"{imports}\n\n{body}";
    }
}
