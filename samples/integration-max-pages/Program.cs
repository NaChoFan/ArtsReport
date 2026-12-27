using ArtsReport.Integration;

// 普通业务宿主直接引用产品DLL，不需要Demo框架、Web服务或设备查询。
const string template = """
    {"pages":[{"settings":{"width":80,"height":100,"topMargin":4,"bottomMargin":4},
      "bands":[{"kind":"Data","height":55,"rowCount":5,"components":[
        {"$type":"text","width":60,"height":8,"text":"合成凭证"}]}]}]}
    """;
using Report report = await Report.FromStringAsync(template);

// 设置持续上限；两次普通准备都应用它，本次限页只能再收紧，不会抹掉模板配置。
report.MaxPages = 2;
if ((await report.PrepareAsync()).Pages.Count != 2 || (await report.PrepareAsync()).Pages.Count != 2)
    throw new InvalidOperationException("持续上限未生效。");
Console.WriteLine("持续准备：2页");
if ((await report.PrepareAsync(pagesLimit: 1)).Pages.Count != 1 || report.MaxPages != 2)
    throw new InvalidOperationException("本次限页污染持续配置。");

// 模板自己保存上限；不是保存已准备的页面或业务数据。
foreach (string format in new[] { "json", "xml", "frx" })
{
    using Report reopened = await Report.FromStringAsync(await report.SaveToStringAsync("voucher." + format), "voucher." + format);
    if (reopened.MaxPages != 2 || (await reopened.PrepareAsync()).Pages.Count != 2)
        throw new InvalidOperationException("模板上限没有保留。");
    Console.WriteLine(format + "重开：2页");
}

// 只有宿主确认需要完整输出时才取消上限；不会在普通Prepare里偷偷清除此设置。
report.MaxPages = 0;
if ((await report.PrepareAsync()).Pages.Count != 5) throw new InvalidOperationException("取消上限未恢复完整准备。");
Console.WriteLine("取消上限：5页");
