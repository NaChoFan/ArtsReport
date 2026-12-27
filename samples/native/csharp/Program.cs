using System.Text;
using NativeSmokeTest.Checks;
using NativeSmokeTest.Interop;

string libraryPath = args.Length > 0 ? args[0] : ResolveDefaultLibraryName();
using NativeReportLibrary native = NativeReportLibrary.Load(libraryPath);

string root = FindRepositoryRoot(AppContext.BaseDirectory);
string template = File.ReadAllText(Path.Combine(root, "samples", "templates", "invoice.artsreport.json"), Encoding.UTF8);
string data = File.ReadAllText(Path.Combine(root, "samples", "data", "invoice-items.json"), Encoding.UTF8);
// 第二个参数允许验收构建写入独立目录，避免覆盖已经归档的示例产物。
string outputDirectory = args.Length > 1 ? Path.GetFullPath(args[1]) : Path.Combine(root, "artifacts", "native-sample");
Directory.CreateDirectory(outputDirectory);

Console.WriteLine("Printers:");
string printersJson = native.GetPrinters();
using (var printers = System.Text.Json.JsonDocument.Parse(printersJson))
{
    foreach (var printer in printers.RootElement.EnumerateArray())
        if (string.IsNullOrWhiteSpace(printer.GetProperty("name").GetString()) || printer.GetProperty("status").GetString() != "Unknown")
            throw new InvalidOperationException("真实队列列表必须遵守camelCase契约，不能伪造Ready设备。");
    Console.WriteLine($"Configured queues: {printers.RootElement.GetArrayLength()} (online state not queried).");
}

string options = "{\"templateFileName\":\"invoice.artsreport.json\",\"dataSourceName\":\"Items\"}";
string htmlPath = Path.Combine(outputDirectory, "preview.html");
string pdfPath = Path.Combine(outputDirectory, "preview.pdf");

native.RenderPreviewHtml(template, data, htmlPath, options);
native.ExportPdf(template, data, pdfPath, options);

string preview = File.ReadAllText(htmlPath, Encoding.UTF8);
if (!preview.Contains("铅笔", StringComparison.Ordinal) || !preview.Contains("文件夹", StringComparison.Ordinal))
    throw new InvalidOperationException("运行时JSON数据没有进入原生HTML预览。");
VerifyPdfSignature(pdfPath);

Console.WriteLine($"HTML: {htmlPath}");
Console.WriteLine($"PDF:  {pdfPath}");

if (args.Contains("--verify-expressions", StringComparer.Ordinal))
{
    ConstantExpressionSmoke.Verify(native, outputDirectory);
    ConstantExpressionSmoke.VerifyCSharpSdk(libraryPath, outputDirectory);
}

if (args.Contains("--verify-json-schema", StringComparer.Ordinal))
{
    JsonSchemaSmoke.Verify(native, root, outputDirectory);
}

if (args.Contains("--verify-table-behavior", StringComparer.Ordinal))
{
    TableBehaviorSmoke.Verify(native, root, outputDirectory);
}

if (args.Contains("--verify-frx-strict", StringComparer.Ordinal))
{
    StrictFrxSmoke.Verify(native, root, outputDirectory);
}

if (args.Contains("--verify-xml", StringComparer.Ordinal))
{
    string xml = File.ReadAllText(Path.Combine(root, "samples", "templates", "native-aot-basic.artsreport.xml"), Encoding.UTF8);
    string xmlPath = Path.Combine(outputDirectory, "xml-preview.html");
    native.RenderPreviewHtml(xml, null, xmlPath, "{\"templateFileName\":\"native.artsreport.xml\",\"parameters\":{\"Caption\":\"原生XML参数验收\"}}");
    if (!File.ReadAllText(xmlPath).Contains("原生XML参数验收", StringComparison.Ordinal))
        throw new InvalidOperationException("原生XML模板和参数未进入实际HTML输出。");
    Console.WriteLine("Native XML template + parameters: passed.");
    string componentsXml = File.ReadAllText(Path.Combine(root, "samples", "templates", "native-aot-components.artsreport.xml"), Encoding.UTF8);
    string componentsPath = Path.Combine(outputDirectory, "xml-components.html");
    native.RenderPreviewHtml(componentsXml, null, componentsPath, "{\"templateFileName\":\"components.artsreport.xml\"}");
    string componentsHtml = File.ReadAllText(componentsPath);
    foreach (string expected in new[] { "XML嵌套正文", "XML表格正文", "XML维度", ">3.5</", "class=\"cellular-grid\"" })
        if (!componentsHtml.Contains(expected, StringComparison.Ordinal)) throw new InvalidOperationException($"原生XML组件输出缺少{expected}。");
    string componentsPdf = Path.Combine(outputDirectory, "xml-components.pdf");
    native.ExportPdf(componentsXml, null, componentsPdf, "{\"templateFileName\":\"components.artsreport.xml\"}");
    VerifyPdfSignature(componentsPdf);
    Console.WriteLine("Native XML cellular/container/table/line/Matrix + JSON data HTML/PDF: passed.");
}

foreach (var fixture in new[] {
    (Flag: "--verify-table-rows", File: "advanced-native-table-row-pagination.frx", Prefix: "table-rows", Right: "C"),
    (Flag: "--verify-table-columns", File: "advanced-native-table-column-pagination.frx", Prefix: "table-columns", Right: "B") })
{
    if (!args.Contains(fixture.Flag, StringComparer.Ordinal)) continue;
    string frx = File.ReadAllText(Path.Combine(root, "samples", "fastreport", fixture.File), Encoding.UTF8);
    foreach (string order in new[] { "AcrossThenDown", "DownThenAcross" })
    {
        string ordered = frx.Replace("Layout=\"AcrossThenDown\"", $"Layout=\"{order}\"", StringComparison.Ordinal);
        string path = Path.Combine(outputDirectory, $"{fixture.Prefix}-{order}.html");
        native.RenderPreviewHtml(ordered, null, path, "{\"templateFileName\":\"rows.frx\"}");
        string tableHtml = File.ReadAllText(path, Encoding.UTF8);
        if (System.Text.RegularExpressions.Regex.Matches(tableHtml, "<table").Count != 4)
            throw new InvalidOperationException("原生表行列分页必须输出四个横纵片段。");
        string[] expected = order == "AcrossThenDown" ? ["A1", $"{fixture.Right}1", "A2", $"{fixture.Right}2"] : ["A1", "A2", $"{fixture.Right}1", $"{fixture.Right}2"];
        int previous = -1;
        foreach (string text in expected)
        {
            int position = tableHtml.IndexOf($">{text}</", previous + 1, StringComparison.Ordinal);
            if (position < 0) throw new InvalidOperationException($"原生表行分页正文顺序缺少{text}。");
            previous = position;
        }
        string outputPdf = Path.Combine(outputDirectory, $"{fixture.Prefix}-{order}.pdf");
        native.ExportPdf(ordered, null, outputPdf, "{\"templateFileName\":\"rows.frx\"}"); VerifyPdfSignature(outputPdf);
        if (System.Text.RegularExpressions.Regex.Matches(Encoding.Latin1.GetString(File.ReadAllBytes(outputPdf)), @"/Type\s*/Page\b").Count != 4)
            throw new InvalidOperationException("原生表行分页PDF必须包含四页。");
    }
    Console.WriteLine($"Native FRX {fixture.Prefix} PageBreak/Keep + both 2D orders HTML/PDF: passed.");
}

if (args.Contains("--verify-table-spans", StringComparer.Ordinal))
{
    string frx = File.ReadAllText(Path.Combine(root, "samples", "fastreport", "advanced-native-table-rowspan-pages.frx"), Encoding.UTF8);
    foreach (string order in new[] { "AcrossThenDown", "DownThenAcross" })
    {
        string ordered = frx.Replace("Layout=\"AcrossThenDown\"", $"Layout=\"{order}\"", StringComparison.Ordinal);
        string path = Path.Combine(outputDirectory, $"table-spans-{order}.html");
        native.RenderPreviewHtml(ordered, null, path, "{\"templateFileName\":\"spans.frx\"}");
        string html = File.ReadAllText(path, Encoding.UTF8);
        var tables = System.Text.RegularExpressions.Regex.Matches(html, @"<table\b[\s\S]*?</table>").Select(match => match.Value).ToArray();
        int continuation = order == "AcrossThenDown" ? 2 : 1;
        int firstRight = order == "AcrossThenDown" ? 1 : 2;
        if (tables.Length != 4 || !tables[0].Contains("Span-A", StringComparison.Ordinal)
            || tables[continuation].Contains("Span-A", StringComparison.Ordinal) || !tables[continuation].Contains("Span-J", StringComparison.Ordinal)
            || !tables[firstRight].Contains("R0", StringComparison.Ordinal) || !tables[3].Contains("R2", StringComparison.Ordinal))
            throw new InvalidOperationException("原生跨页RowSpan锚点或实际页序不正确。");
        foreach (char letter in "ABCDEFGHIJ")
            if (System.Text.RegularExpressions.Regex.Matches(html, $"Span-{letter}").Count != 1)
                throw new InvalidOperationException($"原生跨页合并格正文Span-{letter}出现次数不是1。");
        string pdf = Path.Combine(outputDirectory, $"table-spans-{order}.pdf");
        native.ExportPdf(ordered, null, pdf, "{\"templateFileName\":\"spans.frx\"}"); VerifyPdfSignature(pdf);
        if (System.Text.RegularExpressions.Regex.Matches(Encoding.Latin1.GetString(File.ReadAllBytes(pdf)), @"/Type\s*/Page\b").Count != 4)
            throw new InvalidOperationException("原生跨页合并格PDF必须包含四页。");
    }
    Console.WriteLine("Native FRX RowSpan + remaining text + both 2D orders HTML/PDF: passed.");
}

static void VerifyPdfSignature(string path)
{
    using FileStream pdf = File.OpenRead(path);
    Span<byte> signature = stackalloc byte[4];
    if (pdf.Read(signature) != 4 || Encoding.ASCII.GetString(signature) != "%PDF")
        throw new InvalidOperationException("原生PDF产物缺少有效文件头。");
}

static string ResolveDefaultLibraryName()
{
    if (OperatingSystem.IsWindows())
    {
        return "ArtsReportPrint.dll";
    }

    if (OperatingSystem.IsMacOS())
    {
        return "libArtsReportPrint.dylib";
    }

    return "libArtsReportPrint.so";
}

static string FindRepositoryRoot(string startDirectory)
{
    DirectoryInfo? directory = new(startDirectory);

    while (directory is not null)
    {
        if (Directory.Exists(Path.Combine(directory.FullName, "samples", "templates")))
        {
            return directory.FullName;
        }

        directory = directory.Parent;
    }

    throw new InvalidOperationException("找不到仓库根目录，请从 ArtsReport 仓库内运行示例。");
}
