using System.Text;
using ArtsReport.Integration;
using ArtsReport.Rendering;

// 只使用产品DLL，实际宿主可将这段正文替换为授权的数据库模板或文件内容。
const string template = """
    {"parameters":[{"name":"凭证","defaultValue":"合成挂号","parameters":[
      {"name":"收费","parameters":[{"name":"金额","dataType":"Decimal","defaultValue":"17.00"}]}]}],
    "pages":[{"bands":[{"kind":"ReportTitle","height":8,"components":[
      {"$type":"text","width":75,"height":6,"text":"[Parameters.凭证] / [Parameters.凭证.收费.金额]"}]}]}]}
    """;

// 先加载定义，再按完整父子路径传入业务值；金额保留decimal，不写进模板默认值。
using Report report = await Report.FromStringAsync(template);
report.SetParameterValue("凭证.收费.金额", 12.50m);
await report.PrepareAsync();
Console.Write(Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Csv)).Content));

// 三格式实际重开新实例；运行值没有进入已保存模板，默认金额仍为17.00。
foreach (string format in new[] { "json", "xml", "frx" })
{
    string saved = await report.SaveToStringAsync("voucher." + format);
    using Report reopened = await Report.FromStringAsync(saved, "voucher." + format);
    if (!Equals("17.00", reopened.GetParameterValue("凭证.收费.金额")))
        throw new InvalidOperationException("嵌套参数默认值未正确往返。");
    Console.WriteLine(format + "：默认金额=" + reopened.GetParameterValue("凭证.收费.金额"));
}
