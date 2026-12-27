using Demo.WinForms.Verification;
using Demo.WinForms.Views;
namespace Demo.WinForms;
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--verify"]) return DemoVerification.Run();
        ApplicationConfiguration.Initialize();
        Application.Run(new DemoForm());
        return 0;
    }
}
