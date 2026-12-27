namespace Demo.Web.Services;

/// <summary>
/// 校验浏览器回传的服务端模板编号，杜绝目录穿越与任意磁盘路径写入风险。
/// </summary>
public static class TemplateIdValidator
{
    /// <summary>
    /// 验证模板编号必须为 32 位十六进制 GUID（格式 <c>N</c>）；为空时签发新编号。
    /// </summary>
    /// <param name="templateId">浏览器回传的模板编号，可为空。</param>
    /// <returns>合法的 32 位模板编号。</returns>
    /// <exception cref="InvalidOperationException">当非空编号不符合 32 位 GUID 格式时抛出。</exception>
    public static string ResolveOrCreate(string? templateId)
    {
        if (string.IsNullOrWhiteSpace(templateId))
        {
            return Guid.NewGuid().ToString("N");
        }

        if (!Guid.TryParseExact(templateId, "N", out _))
        {
            throw new InvalidOperationException("模板编号无效：仅允许使用服务端签发的 32 位编号。");
        }

        return templateId;
    }

    /// <summary>
    /// 根据已验证的模板编号生成位于服务程序 <c>ReportTemp</c> 目录下的安全文件路径。
    /// </summary>
    /// <param name="validatedId">已通过 <see cref="ResolveOrCreate"/> 校验的模板编号。</param>
    /// <returns>受控临时目录内的模板绝对路径。</returns>
    public static string GetStoragePath(string validatedId)
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "ReportTemp");
        return Path.Combine(folder, $"{validatedId}.artsreport.json");
    }
}
