using System.Globalization;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Excel;
using ArtsReport.Layout;

if (RuntimeFeature.IsDynamicCodeSupported)
    throw new InvalidOperationException("本探针必须发布为Native AOT后运行，不能把普通dotnet run当作原生验收。");
if (args.Length != 2)
    throw new ArgumentException("需要人工FRX样本完整路径和独立输出目录两个参数。");
string fixture = Path.GetFullPath(args[0]); string outputDirectory = Path.GetFullPath(args[1]);
Directory.CreateDirectory(outputDirectory);
int cases = 0;
foreach (var order in new[] { ReportTablePageOrder.AcrossThenDown, ReportTablePageOrder.DownThenAcross })
    foreach (string kind in new[] { "number", "date", "duration", "plain", "boolean" })
    {
        await using FileStream input = File.OpenRead(fixture);
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
        var table = (TableObject)report.Pages[0].Bands[0].Components[0]; table.PageOrder = order;
        var cell = table.Rows[0].Cells[0]; object value = 12.5m; string expected = "12.5";
        if (kind != "number") cell.NumberFormat = null;
        if (kind == "date") { value = new DateTime(2026, 10, 22); cell.ValueFormat = new() { Kind = ReportValueFormatKind.Date, Format = "yyyy-MM-dd" }; expected = ((DateTime)value).ToOADate().ToString(CultureInfo.InvariantCulture); }
        if (kind == "duration") { value = TimeSpan.FromDays(2); cell.FormatString = "[h]:mm:ss"; expected = "2"; }
        if (kind == "plain") { cell.Expression = null; cell.Text = "12.5"; }
        if (kind == "boolean") { value = true; expected = "1"; }
        int calls = 0;
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { EvaluateExpression = (_, _) => { calls++; return value; } });
        var cells = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)
            .Select(component => (TableLayoutContent)component.Content!).SelectMany(content => content.Rows).SelectMany(row => row.Cells)
            .Where(item => item.Text.Length > 0).ToArray();
        if (layout.Pages.Count != 4 || cells.Length != 4 || cells.Count(item => !item.PreserveText) != 1
            || cells.Any(item => item.Text != cells[0].Text) || calls != (kind == "plain" ? 0 : 1))
            throw new InvalidOperationException($"{kind}/{order}的布局原值、显示副本或求值次数不正确。");
        var output = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        VerifyWorkbook(output.Content, expected, cells[0].Text);
        string path = Path.Combine(outputDirectory, $"{kind}-{order}.xlsx"); await File.WriteAllBytesAsync(path, output.Content);
        Console.WriteLine($"AOT {kind}/{order}: 4 sheets, 1 native value, 3 display strings; passed."); cases++;
    }
Console.WriteLine($"Native AOT value ownership: {cases} cases passed; dynamic code: false; printing: not invoked.");

// 直接检查实际AOT生成的工作簿，不能只凭ZIP签名声称四页/原值数量通过。
static void VerifyWorkbook(byte[] content, string expectedValue, string expectedText)
{
    using ZipArchive zip = new(new MemoryStream(content));
    var sheets = zip.Entries.Where(entry => entry.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal)
        && entry.FullName.EndsWith(".xml", StringComparison.Ordinal)).ToArray();
    XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    List<string> values = []; int strings = 0;
    foreach (var part in sheets)
    {
        using var input = part.Open(); var xml = XDocument.Load(input);
        values.AddRange(xml.Descendants(s + "v").Select(value => value.Value));
        strings += xml.Descendants(s + "c").Count(cell => (string?)cell.Attribute("t") == "inlineStr"
            && cell.Descendants(s + "t").Any(text => text.Value == expectedText));
    }
    if (sheets.Length != 4 || values.Count != 1 || values[0] != expectedValue || strings != 3)
        throw new InvalidOperationException("实际AOT工作簿的工作表、原生值或显示字符串数量不正确。");
}
