using Demo.DllReference.Examples;

// 命令行参数说明：依次传入 模板路径、业务数据 JSON 路径、新建 PDF 输出路径。
if (args.Length != 3)
{
    Console.Error.WriteLine("用法：DllReference <模板路径> <数据JSON路径> <新PDF路径>");
    Console.Error.WriteLine("示例：DllReference templates/sales.artsreport.json data.json output/invoice.pdf");
    return 2;
}

try
{
    int bytes = await DllIntegrationRunner.ExportPdfAsync(
        templatePath: args[0],
        dataJsonPath: args[1],
        outputPdfPath: args[2]);

    Console.WriteLine($"PDF 已生成，共 {bytes:N0} 字节：{Path.GetFullPath(args[2])}");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"生成失败：{ex.Message}");
    return 1;
}
