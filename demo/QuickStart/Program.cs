using Demo.QuickStart.Examples;

// 最小接入入口：运行一次在独立目录中生成一张新的销售清单 PDF，不覆盖历史输出文件。
string outputDirectory = args.Length > 0
    ? Path.GetFullPath(args[0])
    : Path.Combine(Environment.CurrentDirectory, "output");

Directory.CreateDirectory(outputDirectory);
string outputPath = Path.Combine(outputDirectory, $"sales-{Guid.NewGuid():N}.pdf");

int byteCount = await SalesList.ExportSalesListToPdfAsync(
    outputPath,
    caption: "销售清单 · 快速入门");

Console.WriteLine($"已生成销售清单 PDF（{byteCount:N0} 字节）：{outputPath}");
