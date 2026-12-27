using System.Text;
using ArtsReport.Integration;
using ArtsReport.Rendering;
using BusinessObjectLevel.Models;

// 脱敏合成两张挂号类单据；真实系统负责查询并传入DTO，不在报表模板里查询HIS数据库。
RegistrationRow[] rows =
[
    new() { Name = "合成挂号0012", Lines = [new() { Price = 12.50m }] },
    new() { Name = "合成挂号0013", Lines = [new() { Price = 3m }, new() { Price = 5m }] },
];

// 1. 读入模板。此例内嵌模板便于独立运行，业务中可以换成LoadAsync(模板文件)。
using Report report = await Report.FromStringAsync("""
{"dataSources":[
 {"name":"Header","referenceName":"Clinic.Orders","kind":"Object","enabled":true,"fields":[{"name":"Name"}]},
 {"name":"Details","referenceName":"Clinic.Orders.Lines","kind":"Object","enabled":true,"fields":[{"name":"Price","dataType":"Decimal"}]}],
 "pages":[{"bands":[
 {"name":"Master","kind":"Data","dataSourceName":"Header","height":8,"components":[{"$type":"text","width":65,"height":6,"expression":"[Fields.Name]"}]},
 {"name":"Detail","kind":"Data","dataSourceName":"Details","parentBandName":"Master","height":8,"components":[{"$type":"text","width":45,"height":6,"expression":"[Fields.Price]"}]}]}]}
""");

// 2. 注册表头和直接集合明细，名称与模板ReferenceName一致；不在注册时读取业务行。
// 此模板已显式启用Header/Details；新建的未知数据源仍默认禁用，不能自动开放取数。
report.RegisterData(rows, "Clinic.Orders", maxNestingLevel: 2);

// 3. 准备一次，再读取同一批输出；每张主单只显示自己的明细，不按空自然键混合。
await report.PrepareAsync();
Console.Write(Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Csv)).Content));
// 全程无需HTTP、MVVM、窗口或打印设备。此例不代表真实患者数据/票据出纸验收。
