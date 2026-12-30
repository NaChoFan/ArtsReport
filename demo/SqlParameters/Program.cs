using Demo.SqlParameters.Views;

namespace Demo.SqlParameters;

/// <summary>演示由报表维护订单查询、业务系统传入查询条件的桌面接入方式。</summary>
internal static class Program
{
    /// <summary>在单线程单元启动窗体，等待用户选择操作后再读取模板。</summary>
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new DemoForm());
    }
}
