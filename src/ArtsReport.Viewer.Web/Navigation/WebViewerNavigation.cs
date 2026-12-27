using ArtsReport.Layout;

namespace ArtsReport.Viewer.Web.Navigation;

/// <summary>一次交互 HTML 生成期间的导航信息，只向页面暴露临时命令。</summary>
/// <param name="StartPage">从明细返回的来源物理页，首次打开为一。</param>
/// <param name="BackCommand">返回命令标识，处于根视图时为空。</param>
/// <param name="Register">根据当前物理页和准备组件分配命令，未授权时返回空。</param>
internal sealed record WebViewerNavigation(int StartPage, string? BackCommand, Func<int, LayoutComponent, string?> Register);
