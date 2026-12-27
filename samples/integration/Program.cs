using ArtsReport.Integration;
using ArtsReport.Rendering;

// 宿主集成最小入口：只读模板/业务JSON并导出，不执行脚本、不启动UI、不调用打印或设备枚举。
if (args.Length != 4)
{
    Console.Error.WriteLine("用法：HostIntegrationSmoke <模板路径> <JSON正文文件> <数据源Name> <新输出文件路径>");
    return 2;
}

try
{
    string output = Path.GetFullPath(args[3]);
    RenderFormat format = Path.GetExtension(output).ToLowerInvariant() switch
    {
        ".html" => RenderFormat.Html, ".pdf" => RenderFormat.Pdf, ".xlsx" => RenderFormat.Xlsx,
        ".docx" => RenderFormat.Docx, ".csv" => RenderFormat.Csv, ".svg" => RenderFormat.Svg,
        ".png" => RenderFormat.Png, _ => throw new ArgumentException("输出后缀不受支持。"),
    };
    if (File.Exists(output)) throw new IOException("输出文件已存在，请使用新路径，避免把旧结果当作本次成功。");
    using Report report = new();
    await report.LoadAsync(Path.GetFullPath(args[0]));
    // 正式宿主也应校验源名，不能把注册拼写错误变成继续查询模板原SQL。
    if (!report.Document.DataSources.Any(source => source.Enabled && string.Equals(source.Name, args[2], StringComparison.OrdinalIgnoreCase)))
        throw new ArgumentException("模板中不存在此启用数据源Name。注册不会自动创建或启用数据源。");
    report.RegisterJsonData(args[2], await File.ReadAllTextAsync(Path.GetFullPath(args[1])));
    report.SetParameter("Customer", "接入验证客户");
    report.SetParameter("Caption", "宿主数据接入验证");
    RenderResult result = await report.RenderAsync(format);
    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
    // CreateNew防止检查后的竞态覆盖；失败路径不能继续使用上次预览文件或提交打印。
    await using FileStream file = new(output, FileMode.CreateNew, FileAccess.Write, FileShare.None);
    await file.WriteAsync(result.Content);
    Console.WriteLine($"已导出 {format}，{result.Content.Length} 字节；未调用打印。");
    return 0;
}
catch (Exception exception)
{
    // 验证工具不输出业务正文、SQL、连接字符串或模板内容；宿主可接入脱敏的关联ID诊断。
    Console.Error.WriteLine($"接入验证失败（{exception.GetType().Name}）；未调用打印。请检查模板、源名、数据契约及输出路径。");
    return 1;
}
