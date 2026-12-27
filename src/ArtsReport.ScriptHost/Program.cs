using ArtsReport.Integration;
using ArtsReport.Integration.ScriptHosting;

// 每个进程仅服务一个可信脚本会话，不对外监听，也不接受模板路径或命令行脚本文本。
using var report = new Report();
var template = new ScriptTemplate();
await ScriptHostProcess.RunAsync(request => report.DispatchScriptRequestAsync(request, template)).ConfigureAwait(false);
