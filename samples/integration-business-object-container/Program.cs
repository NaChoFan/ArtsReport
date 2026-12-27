using System.Text;
using ArtsReport.Integration;
using ArtsReport.Rendering;
using BusinessObjectContainer.Models;

// 脱敏合成数据：明细藏在Care这个复杂属性中，业务系统不需要提前拍平。
Registration[] rows =
[
    new() { Name = "合成挂号0012", Care = new() { Lines = [new() { Price = 12.50m }] } },
    new() { Name = "合成挂号0013", Care = null },
];

// 1. 模板用完整稳定路径绑定明细，Care本身不创建数据表或虚假父行。
using Report report = await Report.FromStringAsync("""
{"dataSources":[
 {"name":"Header","referenceName":"Clinic.Orders","kind":"Object","enabled":true},
 {"name":"Details","referenceName":"Clinic.Orders.Care.Lines","kind":"Object","enabled":true}],
 "pages":[{"settings":{"width":80,"height":100,"leftMargin":4,"rightMargin":4,"topMargin":4,"bottomMargin":4},"bands":[
 {"name":"Master","kind":"Data","dataSourceName":"Header","height":8,"components":[{"$type":"text","width":65,"height":6,"expression":"[Fields.Name]"}]},
 {"name":"Detail","kind":"Data","dataSourceName":"Details","parentBandName":"Master","height":8,"components":[{"$type":"text","width":45,"height":6,"expression":"[Fields.Price]"}]}]}]}
""");

// 2. 初始层级较浅时，也不能省略模板已保存的Care.Lines；注册不执行getter或查询。
report.RegisterData(rows, "Clinic.Orders", maxNestingLevel: 1);

// 3. 准备一次后导出本批CSV；第二张没有Care对象，不会套用第一张明细。
await report.PrepareAsync();
Console.Write(Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Csv)).Content));
// 不启动HTTP、窗口或打印设备。真实HIS字段与设备纸张仍须另行验收。
