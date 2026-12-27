using System.IO;
using Demo.Examples.Catalog;
using Demo.Wpf.Examples;

namespace Demo.Wpf.Services;

/// <summary>
/// 组合 WPF 桌面专属窗口示例与全量通用报表场景，构建面向开发人员的统一目录。
/// </summary>
public static class DesktopExampleCatalogFactory
{
    /// <summary>
    /// 创建完整的 WPF 示例目录，包含 13 个桌面交互与基础场景以及 25 个离线全功能场景。
    /// </summary>
    /// <param name="shell">系统对话框与确认交互抽象服务。</param>
    /// <returns>按学习路径排序的示例描述符列表。</returns>
    public static IReadOnlyList<ExampleDescriptor> Create(IDesktopShellService shell)
    {
        ArgumentNullException.ThrowIfNull(shell);

        var items = new List<ExampleDescriptor>
        {
            new()
            {
                Id = "desktop-preview",
                Category = ExampleCategory.DesktopUi,
                Title = "打开原生分页预览窗口（ShowAsync）",
                ApiSignature = "await report.LoadAsync(path) → await report.ShowAsync(token)",
                Summary = "加载示例模板并调用 WPF 产品 DLL 内置的原生分页预览窗口（纯原生绘制，不依赖 WebView2）。",
                ExpectedEffect = "在原生预览窗口选择格式导出，或打开系统打印对话框。要试用断打，请选择“分页预览 48 条明细”。",
                SourceResourceName = "DesktopReportExamples.Source.cs",
                SourceFileDisplayName = "Wpf/Examples/DesktopReportExamples.cs",
                SourceReader = () => DesktopReportExamples.ReadMethodSource(nameof(DesktopReportExamples.PreviewReportAsync)),
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "caption",
                        DisplayName = "预览标题参数",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        DefaultValue = "WPF 原生预览示例",
                        Description = "覆盖模板 Parameters.Caption 的运行时标题。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    string caption = ExampleParameterReader.GetString(args, "caption", "WPF 原生预览示例");
                    string message = await DesktopReportExamples.PreviewReportAsync(caption, token);
                    return new ExampleExecutionResult { Summary = message, DetailLog = $"标题参数：{caption}\n{message}" };
                }
            },
            new()
            {
                Id = "desktop-prepared-preview",
                Category = ExampleCategory.DesktopUi,
                Title = "分页预览 48 条明细（PrepareAsync + ShowPreparedAsync）",
                ApiSignature = "var layout = await report.PrepareAsync() → await report.ShowPreparedAsync()",
                Summary = "先一次性完成多条明细的排版快照，再复用该快照打开预览窗口，翻页与导出均无需重新查询数据库。",
                ExpectedEffect = "在“断打设置”中填写已印条数和起印位置，核对新增明细后可导出、打印或恢复整单。",
                SourceResourceName = "DesktopReportExamples.Source.cs",
                SourceFileDisplayName = "Wpf/Examples/DesktopReportExamples.cs",
                SourceReader = () => DesktopReportExamples.ReadMethodSource(nameof(DesktopReportExamples.PreviewPreparedSalesAsync)),
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "rowCount",
                        DisplayName = "明细条数",
                        TypeName = "int",
                        Kind = ExampleParameterKind.Integer,
                        DefaultValue = "48",
                        Description = "生成的模拟商品记录条数（1～500，默认 48 条自动跨多页）。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "caption",
                        DisplayName = "单据标题",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        DefaultValue = "销售明细 · 分页快照预览",
                        Description = "显示在报表顶部的单据主标题。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    int rowCount = ExampleParameterReader.GetInt(args, "rowCount", 48, 1, 500);
                    string caption = ExampleParameterReader.GetString(args, "caption", "销售明细 · 分页快照预览");
                    string message = await DesktopReportExamples.PreviewPreparedSalesAsync(rowCount, caption, token);
                    return new ExampleExecutionResult { Summary = message, DetailLog = message };
                }
            },
            new()
            {
                Id = "desktop-export-pdf",
                Category = ExampleCategory.DesktopUi,
                Title = "导出示例 PDF 到指定文件",
                ApiSignature = "var result = await report.RenderAsync(RenderFormat.Pdf)",
                Summary = "弹出系统保存对话框让用户选择目标位置，并调用 RenderAsync 生成 PDF 字节直接落盘。",
                ExpectedEffect = "在选定路径生成可打开的 PDF 文件，结果区支持一键打开该文件或定位目录。",
                SourceResourceName = "DesktopReportExamples.Source.cs",
                SourceFileDisplayName = "Wpf/Examples/DesktopReportExamples.cs",
                SourceReader = () => DesktopReportExamples.ReadMethodSource(nameof(DesktopReportExamples.ExportPdfToFileAsync)),
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "caption",
                        DisplayName = "PDF 标题",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        DefaultValue = "WPF 导出 PDF 示例",
                        Description = "写入 PDF 报表的标题参数。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    string? path = await shell.PickSaveFileAsync("report.pdf", "PDF 文件 (*.pdf)|*.pdf");
                    if (string.IsNullOrWhiteSpace(path))
                    {
                        return new ExampleExecutionResult { Summary = "已取消保存 PDF。", DetailLog = "用户在保存对话框中取消了操作。" };
                    }

                    string caption = ExampleParameterReader.GetString(args, "caption", "WPF 导出 PDF 示例");
                    int bytes = await DesktopReportExamples.ExportPdfToFileAsync(path, caption, token);
                    return new ExampleExecutionResult
                    {
                        Summary = $"PDF 已保存（{bytes:N0} 字节）。",
                        DetailLog = $"输出路径：{path}\n文件大小：{bytes:N0} 字节",
                        SavedFilePath = path
                    };
                }
            },
            new()
            {
                Id = "desktop-design-new",
                Category = ExampleCategory.DesktopUi,
                Title = "新建空白模板（打开 WASM 设计器）",
                ApiSignature = "await report.DesignAsync(cancellationToken)",
                Summary = "无需提前创建模板文件，直接启动产品自带的 WebView2 + WASM 报表设计器编辑新模板。",
                ExpectedEffect = "弹出可视化设计器窗口；点击保存时原子写入程序目录 ReportTemp，并通过 report.FileName 返回路径。",
                SourceResourceName = "DesktopReportExamples.Source.cs",
                SourceFileDisplayName = "Wpf/Examples/DesktopReportExamples.cs",
                SourceReader = () => DesktopReportExamples.ReadMethodSource(nameof(DesktopReportExamples.DesignBlankTemplateAsync)),
                Parameters = [],
                ExecuteAsync = async (_, token) =>
                {
                    string? savedPath = await DesktopReportExamples.DesignBlankTemplateAsync(token);
                    return new ExampleExecutionResult
                    {
                        Summary = savedPath is null ? "设计器已关闭（未保存模板）。" : "新模板已保存至本地。",
                        DetailLog = savedPath is null ? "未触发保存，磁盘无新建文件。" : $"保存路径：{savedPath}",
                        SavedFilePath = savedPath
                    };
                }
            },
            new()
            {
                Id = "desktop-design-with-sample",
                Category = ExampleCategory.DesktopUi,
                Title = "带临时样本数据设计模板（不写回模板）",
                ApiSignature = "await report.SetDesignerPreviewDataAsync(json) → await report.DesignAsync()",
                Summary = "向设计器临时注入脱敏商品数据，让设计人员在编辑期按 F5 实时预览效果，同时确保样本不污染模板文件。",
                ExpectedEffect = "打开含 Items 数据源的设计器；点击设计器内“预览”可看到您配置的样本商品。",
                SourceResourceName = "DesktopReportExamples.Source.cs",
                SourceFileDisplayName = "Wpf/Examples/DesktopReportExamples.cs",
                SourceReader = () => DesktopReportExamples.ReadMethodSource(nameof(DesktopReportExamples.DesignWithSampleDataAsync)),
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "sampleItemName",
                        DisplayName = "样本商品名称",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        DefaultValue = "脱敏样本商品",
                        Description = "仅在设计器预览时显示的临时商品名。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "sampleQuantity",
                        DisplayName = "样本数量",
                        TypeName = "int",
                        Kind = ExampleParameterKind.Integer,
                        DefaultValue = "2",
                        Description = "临时样本数量（1～999）。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "samplePrice",
                        DisplayName = "样本单价（元）",
                        TypeName = "decimal",
                        Kind = ExampleParameterKind.Decimal,
                        DefaultValue = "15",
                        Description = "临时样本单价，系统自动计算样本金额。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    string name = ExampleParameterReader.GetString(args, "sampleItemName", "脱敏样本商品");
                    int qty = ExampleParameterReader.GetInt(args, "sampleQuantity", 2, 1, 999);
                    decimal price = ExampleParameterReader.GetDecimal(args, "samplePrice", 15m, 0m, 100000m);
                    string? savedPath = await DesktopReportExamples.DesignWithSampleDataAsync(name, qty, price, token);
                    return new ExampleExecutionResult
                    {
                        Summary = savedPath is null ? "带样本设计已关闭（未保存）。" : "带样本编辑的模板已保存。",
                        DetailLog = savedPath is null ? "未保存模板。" : $"保存路径：{savedPath}",
                        SavedFilePath = savedPath
                    };
                }
            },
            new()
            {
                Id = "desktop-edit-existing",
                Category = ExampleCategory.DesktopUi,
                Title = "编辑已有模板（保存自动回写原路径）",
                ApiSignature = "await report.LoadAsync(path) → await report.DesignAsync()",
                Summary = "选择本地 JSON / XML / FRX 模板并在设计器中打开；点击保存时按原格式原子覆盖原文件。",
                ExpectedEffect = "先弹出文件选择框（默认定位 ReportTemp），随后打开设计器编辑并回写原文件。",
                SourceResourceName = "DesktopReportExamples.Source.cs",
                SourceFileDisplayName = "Wpf/Examples/DesktopReportExamples.cs",
                SourceReader = () => DesktopReportExamples.ReadMethodSource(nameof(DesktopReportExamples.EditExistingTemplateAsync)),
                Parameters = [],
                ExecuteAsync = async (_, token) =>
                {
                    string reportTemp = Path.Combine(AppContext.BaseDirectory, "ReportTemp");
                    string? chosenPath = await shell.PickOpenTemplateAsync("选择要编辑的报表模板（保存将覆盖原文件）", reportTemp);
                    if (string.IsNullOrWhiteSpace(chosenPath))
                    {
                        return new ExampleExecutionResult { Summary = "已取消选择模板。", DetailLog = "未打开设计器。" };
                    }

                    string? finalPath = await DesktopReportExamples.EditExistingTemplateAsync(chosenPath, token);
                    return new ExampleExecutionResult
                    {
                        Summary = "已有模板编辑窗口已关闭。",
                        DetailLog = $"模板文件：{finalPath ?? chosenPath}",
                        SavedFilePath = finalPath ?? chosenPath
                    };
                }
            },
            new()
            {
                Id = "desktop-create-load",
                Category = ExampleCategory.DesktopUi,
                Title = "创建 Report 对象并加载模板",
                ApiSignature = "using var report = new Report(); await report.LoadAsync(path);",
                Summary = "演示最基础的进程内对象初始化与本地模板读取，核验文档名称、页数与参数元数据。",
                ExpectedEffect = "立即在结果区打印已加载的模板名称（第一张报表）与结构统计。",
                SourceResourceName = "DesktopReportExamples.Source.cs",
                SourceFileDisplayName = "Wpf/Examples/DesktopReportExamples.cs",
                SourceReader = () => DesktopReportExamples.ReadMethodSource(nameof(DesktopReportExamples.CreateAndLoadTemplateAsync)),
                Parameters = [],
                ExecuteAsync = async (_, token) =>
                {
                    string info = await DesktopReportExamples.CreateAndLoadTemplateAsync(token);
                    return new ExampleExecutionResult { Summary = "创建对象并加载模板成功。", DetailLog = info };
                }
            },
            new()
            {
                Id = "desktop-save-copy",
                Category = ExampleCategory.DesktopUi,
                Title = "另存模板副本到 ReportTemp",
                ApiSignature = "await report.SaveAsync(targetPath, token)",
                Summary = "加载入门模板后生成独立副本文件保存到 ReportTemp，不覆盖程序自带源模板。",
                ExpectedEffect = "在程序运行目录 ReportTemp 下创建新 JSON 模板文件，可直接点击“打开所在目录”查看。",
                SourceResourceName = "DesktopReportExamples.Source.cs",
                SourceFileDisplayName = "Wpf/Examples/DesktopReportExamples.cs",
                SourceReader = () => DesktopReportExamples.ReadMethodSource(nameof(DesktopReportExamples.SaveTemplateCopyAsync)),
                Parameters = [],
                ExecuteAsync = async (_, token) =>
                {
                    string savedPath = await DesktopReportExamples.SaveTemplateCopyAsync(token);
                    return new ExampleExecutionResult
                    {
                        Summary = "模板副本已保存。",
                        DetailLog = $"副本路径：{savedPath}",
                        SavedFilePath = savedPath
                    };
                }
            },
            new()
            {
                Id = "desktop-bind-data",
                Category = ExampleCategory.DesktopUi,
                Title = "绑定对象数据（显式字段投影）",
                ApiSignature = "report.RegisterData(\"Items\", rows, row => new Dictionary<string, object?> { ... })",
                Summary = "将 C# 业务对象列表通过显式字典投影注册到模板数据源 Items，渲染 CSV 方便核对最终字段值。",
                ExpectedEffect = "结果区输出渲染后的 CSV 明细，清晰显示商品名、数量、单价与计算出的金额。",
                SourceResourceName = "DesktopReportExamples.Source.cs",
                SourceFileDisplayName = "Wpf/Examples/DesktopReportExamples.cs",
                SourceReader = () => DesktopReportExamples.ReadMethodSource(nameof(DesktopReportExamples.BindObjectDataAsync)),
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "productName",
                        DisplayName = "商品名称",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        DefaultValue = "WPF 示例商品",
                        Description = "映射到模板字段 Name 的业务文本。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "quantity",
                        DisplayName = "数量",
                        TypeName = "int",
                        Kind = ExampleParameterKind.Integer,
                        DefaultValue = "2",
                        Description = "商品数量（1～9999）。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "unitPrice",
                        DisplayName = "单价（元）",
                        TypeName = "decimal",
                        Kind = ExampleParameterKind.Decimal,
                        DefaultValue = "100",
                        Description = "商品单价，用于计算 Amount = Quantity * Price。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    string name = ExampleParameterReader.GetString(args, "productName", "WPF 示例商品");
                    int qty = ExampleParameterReader.GetInt(args, "quantity", 2, 1, 9999);
                    decimal price = ExampleParameterReader.GetDecimal(args, "unitPrice", 100m, 0m, 1000000m);
                    string csv = await DesktopReportExamples.BindObjectDataAsync(name, qty, price, token);
                    return new ExampleExecutionResult { Summary = $"对象数据绑定并渲染成功（金额 {qty * price} 元）。", DetailLog = csv };
                }
            },
            new()
            {
                Id = "desktop-set-parameter",
                Category = ExampleCategory.DesktopUi,
                Title = "传入运行时标题参数（SetParameter）",
                ApiSignature = "report.SetParameter(\"Caption\", caption)",
                Summary = "向模板参数 Parameters.Caption 传入本次运行值并导出 CSV 核对替换效果。",
                ExpectedEffect = "结果区直接显示包含您输入标题文案的渲染输出。",
                SourceResourceName = "DesktopReportExamples.Source.cs",
                SourceFileDisplayName = "Wpf/Examples/DesktopReportExamples.cs",
                SourceReader = () => DesktopReportExamples.ReadMethodSource(nameof(DesktopReportExamples.SetParameterAsync)),
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "caption",
                        DisplayName = "Caption 标题参数",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        DefaultValue = "由 WPF 演示台传入的标题",
                        Description = "运行时替换模板表达式 [Parameters.Caption] 的文案。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    string caption = ExampleParameterReader.GetString(args, "caption", "由 WPF 演示台传入的标题");
                    string csv = await DesktopReportExamples.SetParameterAsync(caption, token);
                    return new ExampleExecutionResult { Summary = "标题参数注入成功。", DetailLog = csv };
                }
            },
            new()
            {
                Id = "desktop-trusted-script",
                Category = ExampleCategory.DesktopUi,
                Title = "执行可信 C# 脚本并读取结果",
                ApiSignature = "await report.ExecuteScriptAsync(\"Parameters.Set(...)\")",
                Summary = "执行调用方写定的可信 Roslyn C# 脚本代码，并读回脚本计算后写入的 Caption 参数。",
                ExpectedEffect = "结果区输出 Caption = 脚本计算结果：5。",
                SourceResourceName = "DesktopReportExamples.Source.cs",
                SourceFileDisplayName = "Wpf/Examples/DesktopReportExamples.cs",
                SourceReader = () => DesktopReportExamples.ReadMethodSource(nameof(DesktopReportExamples.ExecuteTrustedScriptAsync)),
                Parameters = [],
                ExecuteAsync = async (_, token) =>
                {
                    string output = await DesktopReportExamples.ExecuteTrustedScriptAsync(token);
                    return new ExampleExecutionResult { Summary = "可信 C# 脚本执行完成。", DetailLog = output };
                }
            },
            new()
            {
                Id = "desktop-list-printers",
                Category = ExampleCategory.DesktopUi,
                Title = "查询本机系统打印队列",
                ApiSignature = "var printers = await report.GetPrintersAsync(token)",
                Summary = "枚举当前操作系统已安装的打印队列，不需要提前加载模板，也不会触发打印。",
                ExpectedEffect = "在结果区列出本机所有打印队列名称（发现队列不代表设备当前在线）。",
                SourceResourceName = "DesktopReportExamples.Source.cs",
                SourceFileDisplayName = "Wpf/Examples/DesktopReportExamples.cs",
                SourceReader = () => DesktopReportExamples.ReadMethodSource(nameof(DesktopReportExamples.GetPrintersAsync)),
                Parameters = [],
                ExecuteAsync = async (_, token) =>
                {
                    IReadOnlyList<string> printers = await DesktopReportExamples.GetPrintersAsync(token);
                    string detail = printers.Count == 0
                        ? "未发现系统打印队列。"
                        : string.Join(Environment.NewLine, printers.Select((name, index) => $"{index + 1}. {name}"));
                    return new ExampleExecutionResult { Summary = $"共发现 {printers.Count} 个系统打印队列。", DetailLog = detail };
                }
            },
            new()
            {
                Id = "desktop-print-default",
                Category = ExampleCategory.DesktopUi,
                Title = "确认后提交打印到系统默认队列",
                ApiSignature = "await report.PrintAsync(new PrintOptions { PrinterName = null, Copies = copies })",
                Summary = "经用户弹窗明确确认后，向操作系统默认打印机提交指定份数的示例报表。",
                ExpectedEffect = "取消弹窗则不执行任何打印；确认后提交作业并返回真实受理回执。",
                SourceResourceName = "DesktopReportExamples.Source.cs",
                SourceFileDisplayName = "Wpf/Examples/DesktopReportExamples.cs",
                SourceReader = () => DesktopReportExamples.ReadMethodSource(nameof(DesktopReportExamples.PrintToDefaultQueueAsync)),
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "copies",
                        DisplayName = "打印份数",
                        TypeName = "int",
                        Kind = ExampleParameterKind.Integer,
                        DefaultValue = "1",
                        Description = "提交给系统打印队列的份数（1～10）。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    int copies = ExampleParameterReader.GetInt(args, "copies", 1, 1, 10);
                    bool confirmed = await shell.ConfirmAsync("确认打印", $"确定向系统默认打印机提交 {copies} 份示例报表吗？");
                    if (!confirmed)
                    {
                        return new ExampleExecutionResult { Summary = "已取消打印。", DetailLog = "用户取消确认，未提交任何打印任务。" };
                    }

                    var result = await DesktopReportExamples.PrintToDefaultQueueAsync(copies, token);
                    return new ExampleExecutionResult
                    {
                        Summary = result.Success ? "已提交至系统默认打印队列。" : "打印提交未成功。",
                        DetailLog = result.Message
                    };
                }
            }
        };

        // 追加全部 25 个跨平台离线功能场景，运行时自动将产出文件落盘至 ReportTemp 供一键打开查看。
        foreach (ExampleDescriptor coreExample in ExampleCatalog.CoreExamples)
        {
            items.Add(WrapForDesktopFileOutput(coreExample));
        }

        return items;
    }

    /// <summary>
    /// 包装无界面功能示例：在桌面端运行时自动将生成的字节文件保存到程序目录 <c>ReportTemp</c> 下的独立文件夹，便于一键打开查看效果。
    /// </summary>
    /// <param name="source">原始离线示例描述符。</param>
    /// <returns>带自动落盘路径能力的示例描述符。</returns>
    private static ExampleDescriptor WrapForDesktopFileOutput(ExampleDescriptor source)
    {
        return new ExampleDescriptor
        {
            Id = source.Id,
            Category = source.Category,
            Title = source.Title,
            ApiSignature = source.ApiSignature,
            Summary = source.Summary,
            ExpectedEffect = source.ExpectedEffect,
            Parameters = source.Parameters,
            DefaultFileName = source.DefaultFileName,
            SourceResourceName = source.SourceResourceName,
            SourceFileDisplayName = source.SourceFileDisplayName,
            SourceReader = source.SourceReader,
            ExecuteAsync = async (arguments, token) =>
            {
                string outputFolder = Path.Combine(AppContext.BaseDirectory, "ReportTemp", Guid.NewGuid().ToString("N"));
                return await source.RunAndSaveAsync(outputFolder, arguments, token);
            }
        };
    }
}
