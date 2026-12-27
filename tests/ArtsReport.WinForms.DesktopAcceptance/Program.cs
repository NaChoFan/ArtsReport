using ArtsReport.WinForms.DesktopAcceptance.Views;

namespace ArtsReport.WinForms.DesktopAcceptance;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        System.Windows.Forms.Application.EnableVisualStyles();
        System.Windows.Forms.Application.Run(new AcceptanceForm());
    }
}
