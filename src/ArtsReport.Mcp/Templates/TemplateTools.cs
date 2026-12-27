using System.Text;
using System.Text.Json.Nodes;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Designer.Abstractions;
using ArtsReport.Serialization;

namespace ArtsReport.Mcp;

// MCP只负责模板设计适配；格式解析与写出始终委托产品唯一模板服务。
internal sealed class TemplateTools(string directory)
{
    private readonly ReportTemplateService _templates = new([
        new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer(), new FrxReportTemplateSerializer()]);
    private readonly TemplateFileStore _files = new(directory);

    internal async Task<object> CallAsync(string name, JsonObject arguments)
    {
        string? sourceHash = null;
        if (name == "describe_model") return await DescribeModelAsync(arguments["typeName"]?.GetValue<string>());
        if (name == "create_template")
        {
            ReportDocument blank = ReportDocumentFactory.CreateBlank();
            blank.Name = arguments["name"]?.GetValue<string>() ?? "AI设计模板";
            return await EncodeAsync(blank, "json");
        }
        if (name == "read_template")
        {
            string sourceName = Required(arguments, "fileName");
            var snapshot = await _files.ReadAsync(sourceName);
            sourceHash = snapshot.Sha256;
            arguments["content"] = snapshot.Content;
            arguments["inputFormat"] = Path.GetExtension(sourceName)[1..];
        }
        ReportDocument report = await _templates.LoadFromStringAsync(Required(arguments, "content"), options: new()
        {
            Format = Format(arguments["inputFormat"]?.GetValue<string>() ?? "json"),
            AllowScripts = true, RejectUnsupportedContent = true, MaximumStringTemplateBytes = 4 * 1024 * 1024,
        });
        if (name == "edit_template")
        {
            string canonical = await SerializeAsync(report, "json");
            string candidate = TemplatePatch.Apply(canonical, (JsonArray)arguments["operations"]!);
            report = await _templates.LoadFromStringAsync(candidate, options: new()
            {
                Format = TemplateFormat.Json, AllowScripts = true, RejectUnsupportedContent = true,
                MaximumStringTemplateBytes = 4 * 1024 * 1024,
            });
        }
        if (name == "add_text")
        {
            ReportBand band = report.Pages.SelectMany(page => page.Bands)
                .Single(item => item.Name == Required(arguments, "bandName"));
            string componentName = Required(arguments, "name");
            if (band.Components.Any(component => component.Name == componentName)) throw new ArgumentException("该带内组件名称已存在。");
            band.Components.Add(new TextObject
            {
                Name = componentName, Text = Required(arguments, "text"),
                Left = Number(arguments, "left", false), Top = Number(arguments, "top", false),
                Width = Number(arguments, "width", true), Height = Number(arguments, "height", true),
            });
        }
        string format = arguments["outputFormat"]?.GetValue<string>() ?? "json";
        IReadOnlyList<ReportValidationIssue> issues = new ReportTemplateValidator().Validate(report);
        bool valid = !issues.Any(issue => issue.Severity == ReportValidationSeverity.Error);
        object[] diagnostics = issues.Select(issue => (object)new
        {
            severity = issue.Severity.ToString(), code = issue.Code, message = issue.Message,
            path = issue.Path, objectId = issue.ObjectId,
        }).ToArray();
        if (name == "validate_template") return new { validated = valid, issues = diagnostics };
        if (name == "preview_template")
        {
            if (!valid) throw new ArgumentException("模板存在结构错误，请先validate_template并修复后预览。");
            return await TemplateDesignPreview.RenderAsync(report);
        }
        string content = await SerializeAsync(report, format);
        if (name == "save_template")
        {
            if (!valid) throw new ArgumentException("模板存在结构错误，未保存：" + string.Join("；", issues.Where(issue => issue.Severity == ReportValidationSeverity.Error).Select(issue => issue.Code + "：" + issue.Message)));
            string fileName = Required(arguments, "fileName");
            if (Format(Path.GetExtension(fileName)[1..]) != Format(format)) throw new ArgumentException("文件扩展名必须匹配outputFormat。");
            string hash = await _files.SaveAsync(fileName, content, arguments["expectedSha256"]?.GetValue<string>());
            return new { fileName, format, saved = true, sha256 = hash, content, issues = diagnostics };
        }
        return new { format, content, sha256 = sourceHash, validated = valid, issues = diagnostics };
    }

    private async Task<object> DescribeModelAsync(string? typeName)
    {
        JsonNode? example = null;
        if (!string.IsNullOrWhiteSpace(typeName))
        {
            Type type = TemplateModelCatalog.Resolve(typeName);
            ReportDocument report = ReportDocumentFactory.CreateBlank();
            if (!type.IsAbstract && typeof(ReportComponent).IsAssignableFrom(type))
                report.Pages[0].Bands[1].Components.Add((ReportComponent)Activator.CreateInstance(type)!);
            JsonNode model = JsonNode.Parse(await SerializeAsync(report, "json"))!;
            if (type == typeof(ReportDocument)) example = model;
            else if (type == typeof(ReportPage)) example = model["pages"]![0];
            else if (type == typeof(ReportBand)) example = model["pages"]![0]!["bands"]![1];
            else if (type == typeof(PageSettings)) example = model["pages"]![0]!["settings"];
            else if (typeof(ReportComponent).IsAssignableFrom(type) && !type.IsAbstract)
                example = model["pages"]![0]!["bands"]![1]!["components"]![0];
        }
        return TemplateModelCatalog.Describe(typeName, example);
    }

    private async Task<object> EncodeAsync(ReportDocument report, string format) => new { format, content = await SerializeAsync(report, format) };

    private async Task<string> SerializeAsync(ReportDocument report, string format)
    {
        using MemoryStream stream = new();
        await _templates.SaveAsync(stream, null, report, new() { Format = Format(format) });
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static TemplateFormat Format(string format) => format switch
    {
        "json" => TemplateFormat.Json, "xml" => TemplateFormat.Xml, "frx" => TemplateFormat.Frx,
        _ => throw new ArgumentException("格式只支持json、xml、frx。"),
    };

    private static string Required(JsonObject arguments, string name) => arguments[name]?.GetValue<string>()
        ?? throw new ArgumentException($"缺少参数：{name}。");

    private static double Number(JsonObject arguments, string name, bool positive)
    {
        double value = arguments[name]?.GetValue<double>() ?? throw new ArgumentException($"缺少参数：{name}。");
        if (!double.IsFinite(value) || (positive ? value <= 0 : value < 0)) throw new ArgumentException($"无效毫米尺寸：{name}。");
        return value;
    }
}
