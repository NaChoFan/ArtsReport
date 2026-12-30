using ArtsReport.NativeSdk;

try
{
    string action = args.SingleOrDefault() ?? "pdf";
    string directory = Environment.GetEnvironmentVariable("ARTSREPORT_RUNTIME_DIR") ?? Environment.CurrentDirectory;
    using var report = new NativeReport(Path.Combine(directory, "ArtsReport.Runtime.dll"));
    report.Load("hello.artsreport.json");
    report.RegisterData("Items", File.ReadAllText("items.json"));
    report.SetParameter("Caption", "销售清单 · C#");
    switch (action)
    {
        case "pdf": report.Prepare(); report.ExportPdf("sales-csharp.pdf"); break;
        case "html": report.Prepare(); report.ExportHtml("sales-csharp.html"); break;
        case "preview": report.Preview(); break;
        case "design": report.Design(flags: ReportFlags.DesignSample); break;
        case "script": Console.WriteLine(report.ExecuteScript("return 6 * 7;")); break;
        case "print": report.Print(); break;
        default: Console.Error.WriteLine("pdf | html | preview | design | script | print"); return 1;
    }
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
