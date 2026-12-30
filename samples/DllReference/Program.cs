using ArtsReport.Integration;
using ArtsReport.Rendering;

if (args.Length != 3)
{
    Console.Error.WriteLine("用法：DllReference <模板路径> <商品 JSON 路径> <新 PDF 路径>");
    return 2;
}

try
{
    using var report = await Report.FromFileAsync(args[0]);
    if (report.GetDataSource("Items")?.Enabled != true)
        throw new ArgumentException("模板必须包含已启用的 Items 数据源。");

    report.RegisterJsonData("Items", await File.ReadAllTextAsync(args[1]));
    report.SetParameter("Caption", "销售发货单");
    var pdf = await report.RenderAsync(RenderFormat.Pdf);

    // 只创建新文件，避免覆盖已有单据。
    string path = Path.GetFullPath(args[2]);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
    await output.WriteAsync(pdf.Content);
    Console.WriteLine(path);
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
