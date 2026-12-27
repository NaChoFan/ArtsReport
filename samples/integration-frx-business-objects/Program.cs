using System.Text;
using ArtsReport.Integration;
using ArtsReport.Rendering;
using ArtsReport.Serialization;
using FrxBusinessObjects.Models;

// 1. 只迁移人工合成的原生层级模板。默认加载仍拒绝此结构，迁移后保存的是产品模板。
string templatePath = Path.Combine(AppContext.BaseDirectory, "native-business-objects.frx");
using Report report = new();
await report.LoadAsync(templatePath, new ReportLoadOptions
{
    ConvertBusinessObjectHierarchy = true,
    RejectUnsupportedContent = true,
});

// 2. 根注册名对应原FRX的ReferenceName，宿主直接提供强类型集合，不需要拼接JSON或添加自然外键。
Registration[] rows =
[
    new() { Name = "合成挂号0012", Lines = [new() { Label = "合成诊查费12.50" }] },
    new() { Name = "合成挂号0013", Lines = [] },
];
report.RegisterData(rows, "Orders", maxNestingLevel: 1);

// 3. Prepare读取本批数据，低初始层级仍满足模板已有明细需求；空第二单不复用第一单明细。
await report.PrepareAsync();
Console.Write(Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Csv)).Content));
// 仅导出内存CSV，不创建窗口、不查询打印设备、不提交打印。真实字段和80mm设备仍需单独验收。
