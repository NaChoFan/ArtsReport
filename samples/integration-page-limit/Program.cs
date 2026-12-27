using System.Text;
using ArtsReport.Integration;
using ArtsReport.Rendering;

// 第一步：加载宿主已授权的模板；这里使用五页合成票，普通DLL接入不需要本地服务。
const string template = """
    {"name":"限页合成示例","pages":[{"settings":{"width":80,"height":80,"topMargin":5,"bottomMargin":5},
      "bands":[{"kind":"Data","height":40,"rowCount":5,"components":[
        {"$type":"text","width":50,"height":8,"text":"合成挂号"}]}]}]}
    """;
using Report report = await Report.FromStringAsync(template);

// 第二步：只生成前一物理页；这是分页上限，不是SQL查询配额，也不是设备纸张设置。
var preview = await report.PrepareAsync(pagesLimit: 1);
if (preview.Pages.Count != 1 || report.Aborted) throw new InvalidOperationException("限页准备状态不正确。");
Console.WriteLine("限页预览：" + preview.Pages.Count);
Console.Write(Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Csv)).Content));

// 第三步：完整输出前显式重新准备全部页面；限制不会泄漏到下一次调用。
var complete = await report.PrepareAsync();
if (complete.Pages.Count != 5 || preview.Pages.Count != 1) throw new InvalidOperationException("完整准备或旧快照隔离不正确。");
Console.WriteLine("完整准备：" + complete.Pages.Count);

// 第四步：限页不写入模板；三种格式重新加载后都保留原五页业务设计。
foreach (string format in new[] { "json", "xml", "frx" })
{
    using Report reopened = await Report.FromStringAsync(await report.SaveToStringAsync("voucher." + format), "voucher." + format);
    int pages = (await reopened.PrepareAsync()).Pages.Count;
    if (pages != 5) throw new InvalidOperationException("模板不应持久化本次限页。");
    Console.WriteLine(format + "重新加载：" + pages);
}
