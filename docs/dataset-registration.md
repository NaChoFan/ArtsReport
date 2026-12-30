# DataSet 与关系接入

## 绑定保护与 JSON 设计入口

以下示例使用 NuGet 包 `ArtsReport.Integration` 版本 `0.1.0-preview.10`。将 `templatePath` 指向 [QuickStart 模板](../demo/QuickStart/hello.artsreport.json)，将商品明细的 JSON 数组正文传入 `itemsJson`。

```csharp
using ArtsReport.Data;
using ArtsReport.Integration;
using ArtsReport.Rendering;

using var report = await Report.FromFileAsync(templatePath);
report.BindingMode = ReportBindingMode.Strict;
report.RegisterJsonData("Items", itemsJson, discoverFields: true);
report.SetParameter("Caption", "销售清单");
var pdf = await report.RenderAsync(RenderFormat.Pdf);
```

- 固定模板可直接使用原来的 `RegisterJsonData("Items", itemsJson)`。从空白稿建立字段时，第三个参数为真会新增并启用新源，已有源保持启用状态、查询和显式类型。只处理平面对象的标量属性，空数组无法推断列时可用 `RegisterDataSchema`。强类型列表仍可用 `RegisterData(orders, "Orders")` 发现公开字段，在新文档中显式启用对应表。不要向设计人员暴露不需要的字段。
- 设计和业务数据分开。单表模板在桌面 `DesignAsync()` 前调用 `await report.SetDesignerSampleAsync("Items", sampleJson)` 传入经批准的 JSON 样本。没有此调用时普通 JSON 和对象列表不会自动发送记录。多表用完整的 `SetDesignerPreviewDataAsync` 信封。自动表快照超限时可选择仅编辑字段和版式，下一次打开仍会独立校验。
- 默认 `Totals` 在输出前检查已启用字典中无条件汇总直接使用的输入列，如 `[Fields.Amount]` 和 `[Items.Amount]`。按字段名忽略大小写，跳过计数、条件汇总、计算列和显式嵌套路径，不推测脚本或复杂表达式的依赖。空数组以及显式传入的 null 仍合法。首行少传 Amount 时给出表名、行号和列名，不回显业务值。
- 只要求部分列时，在准备之前调用 `report.SetRequiredFields("Items", "Name", "Quantity")`。同一表再次设置会替换原清单，传空清单可撤销。准备前检查源和直接列是否启用，每行都需包含这些键，允许显式 null。显式要求在三种模式下均生效，随运行绑定保留，`Clear()` 时清除。
- `Strict` 额外检查全部启用直接列和运行时参数、数据源名。含可选字段的固定格式可传显式 null。已依赖缺列为空语义的旧系统可显式选择 `Compatible`，类型与格式校验继续生效。模式仅影响下一次取数，已准备的快照需重新准备后才会变化。

## 注册 DataSet

通过 `RegisterData(dataSet, name, enableAllTables)` 指定注册域和表的启用方式。要从同一份数据集选择特定的表，可以使用该域和实际表名定位。

```csharp
await report.LoadAsync("sales.frx");
report.RegisterData(dataSet, "Sales", true);
var source = report.GetDataSource("Items");
// 可通过Document.DataSources的ReferenceName找到明确注册域，不靠同名显示别名猜表。
var internalSource = report.Document.DataSources.Single(x => x.ReferenceName == "Sales.Items");
```

## 设计器 F5 直接预览数据集

WinForms、WPF 和 Avalonia 从 `0.1.0-preview.4` 起支持设计器预览数据集。从 `0.1.0-preview.7` 起，可用同一段代码打开已有模板或新建草稿。`dataSet` 只放允许设计人员查看的表和列。新表需要显式启用，已经启用的表可用两参数重载。

```csharp
using var report = new ArtsReport.WinForms.Report();
await report.LoadOrCreateAsync(templatePath);
report.RegisterData(dataSet, "Sales", enableAllTables: true);
await report.DesignAsync();
```

打开设计器时，宿主读取当前行并把快照交给这个窗口。展开左侧“数据”，把 `Items` 下的字段拖到明细带，按 F5 就能查看。空表可以拖字段。源表在窗口打开后发生的变化，需要重新打开设计器才能反映。保存后再次打开或改用另一模板时，请对新文档重新注册。

- 自动预览要求全部启用源都已绑定到当前的整张 `DataTable`。存在其他类型的未绑定源时，仍可拖放字段。需要显示多种来源的数据时可显式提供完整样本。
- 设计时只展示字段，可在注册之后、打开之前调用 `report.ClearDesignerPreviewData()`。要给设计人员展示脱敏行或模拟参数，可用 `SetDesignerPreviewDataAsync` 覆盖自动快照。运行时的参数值不会自动发送。
- 每次预览最多 32 张表、每表 1,000 行，JSON 总计最多 1 MiB。超限不会截断。从 `0.1.0-preview.5` 起，桌面窗口在自动快照超限时会询问是否仅编辑字段和版式。显式样本仍需换成符合限制的数据。
- [WinForms](../demo/WinForms/Views/DemoForm.cs)、[WPF](../demo/Wpf/Views/MainWindow.xaml.cs) 和 [Avalonia](../demo/Avalonia/Views/MainWindow.axaml.cs) 示例均直接注册销售数据集。旧包 `0.1.0-preview.3` 需要显式提供 F5 样本。

## 名称与启用

- 未指定注册域时默认使用 `Data`。例如注册域为 `Sales`、表名为 `Items` 时，字典中的 `ReferenceName` 为 `Sales.Items`。
- 匹配优先使用 `ReferenceName`。旧模板没有引用名时可按内部名称或别名匹配。不同注册域允许有同名表。存在多个可能的匹配时应先消除歧义。
- 新表默认禁用。传入 `enableAllTables: true` 只会启用本次注册的表，传入 `false` 不会关闭已启用的表。
- 注册 `DataTable` 和 `DataView` 时使用真实的 `ColumnName` 和 CLR 类型发现缺少的字段，保留已有的显式字段和计算字段。模板可以保存字段定义，运行时行数据不写入模板。
- 注册结果可以在准备时覆盖原 SQL 源并跳过该连接，模板中的查询文本保持不变。仅在宿主明确提供连接后才执行模板 SQL，详见[数据库连接](integration-guide.md#数据库连接)。

## 关系

注册 `DataSet` 时，关系引用名默认由注册域和关系名构成。已有关系按 `ReferenceName` 匹配，保留原内部名称及启用状态。旧模板中的关系缺少引用名时按 `Name` 匹配。复合键使用真实列名，当前不支持包含逗号的关系列名。

新增关系默认禁用。需要关联导航时请显式启用 `report.Document.DataRelations` 中的对应项。启用表不会自动启用关系。

单独调用 `RegisterData(DataRelation, name)` 时，父子表须已在当前报表中唯一注册。同一张 `DataTable` 注册到多个域会产生歧义。用新表覆盖绑定后，原表不再代表该数据源。使用 JSON、序列、投影或 `DataView` 覆盖时，原整表的关系映射也会失效。

重新加载模板后，请重新注册关系涉及的表。重复注册时应检查字典，已从数据集中删除的表不会自动从模板中消失。每次业务请求使用独立的 `Report`，按顺序执行加载、绑定和导出。原生接口的 JSON 绑定见 [C ABI](native-c-abi.md)。
