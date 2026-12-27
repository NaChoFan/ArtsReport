using System.Text.Json;
using ArtsReport.Web.Engine;
using ArtsReport.Web.Protocol;

// 私有子进程每次仅处理一份输入，不监听端口，不将模板和业务行写入日志。
EngineOutput result;
try
{
    var input = await JsonSerializer.DeserializeAsync<EngineInput>(Console.OpenStandardInput())
        ?? throw new InvalidDataException("缺少报表任务。");
    result = await ReportJob.ExecuteAsync(input);
}
catch (Exception error)
{
    result = new EngineOutput { Error = error.Message };
}
await JsonSerializer.SerializeAsync(Console.OpenStandardOutput(), result);
