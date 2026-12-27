using System.Data;
using System.Text.Json;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Serialization;
using ArtsReport.Web.Protocol;

namespace ArtsReport.Web.Engine;

/// <summary>将旧 Web 宿主的快照交给正式 Report 门面，所有输出复用同一次准备。</summary>
internal static class ReportJob
{
    /// <summary>设计时只交付模型与临时数据，保存时只接受模型，打印时只读取宿主已提供的表。</summary>
    internal static async Task<EngineOutput> ExecuteAsync(EngineInput input)
    {
        using Report report = new();
        if (input.Operation == "save") return await SaveAsync(report, input);
        if (input.Template.Length == 0 && input.Operation == "design")
        {
            report.Clear();
            report.Document.Pages.Add(new ReportPage());
        }
        else
        {
            await report.LoadContentAsync(input.Template, "report.frx", new ReportLoadOptions
            {
                RejectUnsupportedContent = true, RestoreNativeWebDefaults = true
            }, default);
        }

        using DataSet data = CreateData(input);
        if (input.RefreshSchema)
        {
            report.Document.DataSources.Clear();
            report.Document.DataRelations.Clear();
        }
        report.RegisterData(data, input.Name, true);
        foreach (var (name, value) in input.Parameters)
        {
            if (input.Operation == "design" && report.GetParameter(name) is null)
                report.Document.Parameters.Add(new ReportParameter { Name = name });
            report.SetParameter(name, Scalar(value));
        }
        if (input.Operation == "design") return await DesignAsync(report, input);
        if (input.Operation != "prepare") throw new InvalidDataException("未知报表操作。");
        // Web 入口不允许未绑定的模板源回退到宿主文件或数据库。
        foreach (var source in report.Document.DataSources.Where(s => s.Enabled))
            if (!input.Tables.ContainsKey(source.Name) && !input.Tables.Keys.Any(key => source.ReferenceName == input.Name + "." + key))
                throw new InvalidDataException($"未提供数据源 {source.Name}。");
        foreach (var item in report.Document.Pages.SelectMany(p => p.Bands).SelectMany(b => b.Components))
            if (item.FontFamily is string font && input.Fonts.TryGetValue(font, out string? replacement)) item.FontFamily = replacement;
        var layout = await report.PrepareAsync();
        var html = await new HtmlReportRenderer().RenderAsync(new RenderContext
        {
            LayoutDocument = layout, Title = report.Document.Name, Purpose = Layout.Output.RenderPurpose.Preview,
        }).ConfigureAwait(false);
        var pages = new byte[layout.Pages.Count][];
        for (int i = 0; i < pages.Length; i++) pages[i] = await RenderAsync(new() { Pages = [layout.Pages[i]] });
        return new EngineOutput
        {
            Content = System.Text.Encoding.UTF8.GetString(html.Content), Pages = pages,
            Continuous = pages.Length > 1 ? await RenderAsync(layout) : null
        };
    }

    /// <summary>使用打印专属选项，单页和连续纸共用同一渲染路径。</summary>
    private static async Task<byte[]> RenderAsync(ReportLayoutDocument layout) =>
        (await new PngReportExporter().RenderAsync(new RenderContext
        {
            LayoutDocument = layout, Format = RenderFormat.Png, FormatOptions = new PngPrintOptions { TruncatePaperPixels = true, UseWebQrLayout = true }
        })).Content;

    /// <summary>按原始列顺序重建对象列，保留数值及空值语义。</summary>
    private static DataSet CreateData(EngineInput input)
    {
        var data = new DataSet();
        foreach (var (name, source) in input.Tables)
        {
            var table = data.Tables.Add(name);
            foreach (var column in source.Columns) table.Columns.Add(column, typeof(object));
            foreach (var row in source.Rows) table.Rows.Add(row.Select(Scalar).ToArray());
        }
        return data;
    }

    /// <summary>还原 JSON 标量，避免把 JsonElement 交给算术表达式。</summary>
    private static object? Scalar(object? value) => value is JsonElement element ? element.ValueKind switch
    {
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number => element.TryGetDecimal(out decimal number) ? number : element.GetDouble(),
        JsonValueKind.True or JsonValueKind.False => element.GetBoolean(),
        JsonValueKind.Null => null,
        _ => throw new InvalidDataException("数据表仅接受标量字段。")
    } : value;

    /// <summary>模板只包含字典，临时预览数据通过设计器版本一信封独立传输。</summary>
    private static async Task<EngineOutput> DesignAsync(Report report, EngineInput input)
    {
        var dataSources = input.Tables.ToDictionary(pair =>
            report.Document.DataSources.Single(s => s.ReferenceName == input.Name + "." + pair.Key).Name,
            pair => pair.Value.Rows.Select(row => pair.Value.Columns.Zip(row).ToDictionary(x => x.First, x => x.Second)));
        var preview = JsonSerializer.Serialize(new { version = 1, dataSources, parameters = input.Parameters });
        await report.SetDesignerPreviewDataAsync(preview);
        return new EngineOutput { Content = await report.SaveToStringAsync(), PreviewData = preview };
    }

    /// <summary>校验设计器模型并恢复 ADO 表的原生字典元素。二次严格读取成功后才允许宿主提交。</summary>
    private static async Task<EngineOutput> SaveAsync(Report report, EngineInput input)
    {
        await report.LoadContentAsync(input.Template, "report.artsreport.json");
        var xml = XDocument.Parse(await report.SaveToStringAsync("report.frx"), LoadOptions.PreserveWhitespace);
        foreach (var source in xml.Root!.Elements("Dictionary").Elements("BusinessObjectDataSource"))
        {
            if (!input.Tables.Keys.Any(key => (string?)source.Attribute("ReferenceName") == input.Name + "." + key)) continue;
            source.Name = "TableDataSource";
            source.SetAttributeValue("Enabled", (bool?)source.Attribute("Enabled") ?? true);
            source.SetAttributeValue("DataType", "System.Int32");
        }
        // 原生读取器通过文件首字节识别 XML，XDocument.ToString 会丢失声明并保留开头的换行。
        string content = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" + xml.Root.ToString(SaveOptions.DisableFormatting);
        await report.LoadContentAsync(content, "report.frx");
        return new EngineOutput { Content = content };
    }
}
