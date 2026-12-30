using System.IO;
using System.Windows;
using Demo.Warehouse.Services;
using Demo.Warehouse.Verification;
using Demo.Warehouse.ViewModels;
using Demo.Warehouse.Views;

namespace Demo.Warehouse;

/// <summary>仓储示例入口，交互运行与离线验收使用独立目录。</summary>
public partial class App : Application
{
    /// <summary>启动单据工作台，或在指定的独立目录执行无设备验收。</summary>
    /// <param name="e">命令行参数，支持 --verify 空目录或 --pdf 单号 输出文件。</param>
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ArtsReport", "Warehouse");
        if (e.Args.Length > 0)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try
            {
                switch (e.Args)
                {
                    case ["--verify", var directory]:
                        await WarehouseChecks.RunAsync(directory);
                        WorkspaceChecks.Run(directory);
                        break;
                    case ["--pdf", var number, var path]:
                        await new WarehouseSession(root).ExportPdfAsync(number, path);
                        break;
                    default:
                        throw new ArgumentException("用法为 --verify 空目录 或 --pdf 单号 新文件.pdf。");
                }
                Shutdown(0);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                Shutdown(1);
            }
            return;
        }

        try
        {
            var session = new WarehouseSession(root);
            var window = new MainWindow();
            var workspace = new WorkspaceViewModel(session, new WorkspaceDialogs(window));
            window.DataContext = workspace;
            MainWindow = window;
            window.Show();
            await workspace.LoadPrintersAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "仓储工作台启动失败", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }
}
