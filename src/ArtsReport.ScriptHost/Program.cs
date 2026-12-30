using ArtsReport.Integration;
using ArtsReport.Integration.ScriptHosting;

// 每次初始化创建新的报表、模板快照和脚本实例。只有完成清理握手后才接受下一个请求。
Report? report = null;
ScriptTemplate? template = null;
bool retained = false;
bool healthy = true;
try
{
    await ScriptHostProcess.RunAsync(async request =>
    {
        if (request.Version != ScriptProtocolJsonContext.Version)
            throw new InvalidDataException("ScriptHost 协议版本不匹配。");
        if (request.Operation == ScriptOperation.Reset)
        {
            if (report is null || !retained || !healthy || !Guid.TryParseExact(request.Code, "N", out _))
                throw new InvalidDataException("脚本会话未正常结束，不能重置。");
            report.Dispose();
            report = null;
            template = null;
            retained = false;
            return new ScriptReply { Version = ScriptProtocolJsonContext.Version, ResetToken = request.Code };
        }
        if (request.Operation is ScriptOperation.Initialize or ScriptOperation.Execute)
        {
            if (report is not null) throw new InvalidDataException("上一份报表尚未释放。");
            report = new Report();
            template = new ScriptTemplate();
        }
        if (report is null || template is null) throw new InvalidDataException("脚本会话尚未初始化。");
        ScriptReply reply = await report.DispatchScriptRequestAsync(request, template).ConfigureAwait(false);
        healthy &= reply.Error is null && !reply.Aborted;
        if (request.Operation == ScriptOperation.Retain) retained = true;
        return reply;
    }).ConfigureAwait(false);
}
finally
{
    report?.Dispose();
}
