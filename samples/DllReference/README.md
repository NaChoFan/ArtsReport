# 读取外部模板和 JSON 文件

在仓库根目录运行下面的命令。成功后会生成 `output/invoice.pdf`。目标文件已存在时会报错并保留原件，再次运行请换一个文件名。

```powershell
dotnet run --project samples/DllReference -- demo/templates/sales.artsreport.json samples/DllReference/items.json output/invoice.pdf
```

| 参数顺序 | 本例文件 | 内容 |
| --- | --- | --- |
| 1 | [销售单模板](../../demo/templates/sales.artsreport.json) | 已启用 `Items` 的 JSON、XML 或 FRX 模板 |
| 2 | [商品数据](items.json) | JSON 数组，每行包含 `Name`、`Quantity`、`Price` 和 `Amount` |
| 3 | `output/invoice.pdf` | 新文件的路径，会自动创建父目录 |

核心调用在 [Program.cs](Program.cs)。`RegisterJsonData` 接收从文件中读出的 JSON 正文。[项目](DllReference.csproj) 保留原命令名 `DllReference`，直接引用 NuGet.org 的 `ArtsReport.Integration 0.1.0-preview.10`。
