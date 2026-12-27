using ArtsReport.Integration;

// 全程使用合成模板和内存流，不启动服务、窗口或设备打印。
const string template = """
    {"pages":[{"bands":[{"kind":"ReportTitle","height":12,"components":[
      {"$type":"text","width":60,"height":10,"text":"合成历史凭证"}]}]}]}
    """;
using Report original = await Report.FromStringAsync(template);
await original.PrepareAsync();
if (original.IsLoadPrepared || !original.IsPrepared) throw new InvalidOperationException("模板准备状态不正确。");

// 保存的是最终页面，不把模板、运行绑定或重新取数权限夹带进FPX。
using MemoryStream stored = new();
await original.SavePreparedAsync(stored);
stored.Position = 0;

using Report reopened = new();
await reopened.LoadPreparedAsync(stored);
if (!reopened.IsLoadPrepared || !reopened.IsPrepared) throw new InvalidOperationException("历史快照加载状态不正确。");
Console.WriteLine("历史FPX已加载，可消费既有准备页；不代表恢复了可编辑模板。");

// 需要恢复模板业务操作时，宿主显式加载模板并重新准备；不把旧缓存冒充新模板输出。
await reopened.LoadFromStringAsync(template);
if (reopened.IsLoadPrepared) throw new InvalidOperationException("模板加载来源未复位。");
await reopened.PrepareAsync();
Console.WriteLine("当前模板已显式重新准备。");
