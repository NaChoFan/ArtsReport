using System.Collections.Concurrent;

namespace FastReport;

/// <summary>宿主启动时配置的字体替代表，请求开始后按快照使用。</summary>
public static class FontManager
{
    internal static readonly ConcurrentDictionary<string, string> Substitutions = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>按字体族名称注册平台替代字体，不安装系统字体。</summary>
    public static void AddSubstituteFont(string name, string replacement) => Substitutions[name] = replacement;
}
