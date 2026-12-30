# 第一张销售清单

在这个目录执行 `dotnet run`，打开终端打印的 PDF 路径。默认写入当前目录下的 `output`，每次生成新文件。可用 `dotnet run -- ./reports` 指定保存目录。

## 读懂 [Program.cs](Program.cs)

| 调用 | 对应的模板内容 | 可以试着改什么 |
| --- | --- | --- |
| `Report.FromFileAsync(templatePath)` | [hello.artsreport.json](hello.artsreport.json) 定义版式、参数和字段 | 换成具有相同数据源和参数的模板 |
| `RegisterJsonData("Items", json)` | `Items` 的每个对象生成一行明细 | 增加一行商品，合计数量与金额会自动更新 |
| `SetParameter("Caption", title)` | 标题读取 `[Parameters.Caption]` | 改成门店名，只影响本次输出 |
| `RenderAsync(RenderFormat.Pdf)` | 返回的 `Content` 是文件字节 | 换成 `RenderFormat.Xlsx`，同时把文件后缀改成 `.xlsx` |

示例数据中的 `Amount` 是每行的总金额。2 本笔记本共 30 元，3 支签字笔共 12 元。模板在末尾汇总为 5 件、42.00 元。

## 复制到自己的 .NET 8 控制台项目

1. 在项目目录运行 `dotnet add package ArtsReport.Integration --version 0.1.0-preview.10`。
2. 复制 [Program.cs](Program.cs) 和 [hello.artsreport.json](hello.artsreport.json) 到项目目录。
3. 在项目文件的 `<ItemGroup>` 中加入下列配置，让模板随应用一起输出。完整项目见 [Demo.QuickStart.csproj](Demo.QuickStart.csproj)。

```xml
<None Update="hello.artsreport.json" CopyToOutputDirectory="PreserveNewest" />
```

新建控制台项目默认启用隐式引用。把代码移到服务端时，可以直接返回 `pdf.Content`，省去最后写文件的步骤。
