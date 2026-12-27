namespace ArtsReport.Desktop.Views;

/// <summary>集中解析桌面设计器的内嵌 WebView 启用策略。</summary>
internal static class DesktopWebViewPolicy
{
    /// <summary>
    /// 判断是否启用内嵌 WebView。正式桌面设计器默认启用；显式禁用变量优先，
    /// 同时兼容早期版本通过 <c>FUNNYARTS_USE_NATIVE_WEBVIEW=0</c> 进入外部浏览器模式的行为。
    /// </summary>
    /// <param name="legacyPreference">旧版启用变量的值。</param>
    /// <param name="disablePreference">新版显式禁用变量的值。</param>
    /// <returns>应启用内嵌 WebView 时返回 <see langword="true"/>。</returns>
    internal static bool ShouldUseNativeWebView(string? legacyPreference, string? disablePreference)
    {
        if (string.Equals(disablePreference, "1", StringComparison.Ordinal))
        {
            return false;
        }

        return !string.Equals(legacyPreference, "0", StringComparison.Ordinal);
    }
}
