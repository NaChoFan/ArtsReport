using ArtsReport.Integration;
using ArtsReport.Rendering;

// 1. 加载随程序复制到输出目录的销售清单模板。
string templatePath = Path.Combine(AppContext.BaseDirectory, "hello.artsreport.json");
using var report = await Report.FromFileAsync(templatePath);

// 2. Items 是模板中的数据源名，数组中的每个对象对应一行商品。
report.RegisterJsonData("Items", """
    [
      { "Name": "精装笔记本", "Quantity": 2, "Amount": 30.00 },
      { "Name": "中性签字笔", "Quantity": 3, "Amount": 12.00 }
    ]
    """);

// 3. 给模板里的 [Parameters.Caption] 传入本次报表的标题。
report.SetParameter("Caption", "销售清单 · 快速入门");

// 4. 生成 PDF。Web 接口可以直接返回 pdf.Content。
var pdf = await report.RenderAsync(RenderFormat.Pdf);

// 5. 每次保存为新文件，终端显示可以直接打开的完整路径。
var folder = Directory.CreateDirectory(args.Length > 0 ? args[0] : "output");
string path = Path.Combine(folder.FullName, $"sales-{Guid.NewGuid():N}.pdf");
await File.WriteAllBytesAsync(path, pdf.Content);
Console.WriteLine($"已生成销售清单 PDF（{pdf.Content.Length:N0} 字节）：{path}");
