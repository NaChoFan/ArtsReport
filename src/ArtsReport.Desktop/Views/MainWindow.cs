using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using ArtsReport.Desktop.Hosting;

namespace ArtsReport.Desktop.Views;

/// <summary>
/// 表示桌面设计器主窗口。
/// </summary>
public sealed class MainWindow : Window
{
    /// <summary>
    /// 初始化 <see cref="MainWindow"/> 类的新实例。
    /// </summary>
    public MainWindow()
    {
        Title = "ArtsReport · 报表设计器";
        Width = 1280;
        Height = 820;
        MinWidth = 960;
        MinHeight = 640;
        Icon = LoadDefaultIcon();
        Content = CreateLayout();
    }

    private static WindowIcon? LoadDefaultIcon()
    {
        using Stream? stream = typeof(MainWindow).Assembly.GetManifestResourceStream("ArtsReport.Icon.ico");
        return stream is null ? null : new WindowIcon(stream);
    }

    private static Control CreateLayout()
    {
        if (DesignerDesktopRuntime.Host is null)
        {
            return CreateStartupFailurePanel(DesignerDesktopRuntime.StartupError ?? "本地设计器服务未启动。");
        }

        Uri designerUri = DesignerDesktopRuntime.Host?.DesignerUri ?? new Uri("http://127.0.0.1:17860/");

        DockPanel root = new();
        Border statusBar = CreateStatusBar(designerUri);
        DockPanel.SetDock(statusBar, Dock.Bottom);
        root.Children.Add(statusBar);

        root.Children.Add(ShouldUseNativeWebView()
            ? CreateWebView(designerUri)
            : CreateFallbackPanel(designerUri));

        return root;
    }

    private static Control CreateStartupFailurePanel(string message)
    {
        StackPanel panel = new()
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Width = 560,
            Spacing = 12,
        };

        panel.Children.Add(new TextBlock
        {
            Text = "本地设计器启动失败",
            FontSize = 24,
            FontWeight = FontWeight.SemiBold,
        });

        panel.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brushes.Firebrick,
        });

        panel.Children.Add(new TextBlock
        {
            Text = "请检查本机端口占用、防火墙策略和设计器静态资源是否已构建，然后重新启动桌面应用。",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brushes.DimGray,
        });

        return panel;
    }

    private static bool ShouldUseNativeWebView()
    {
        return DesktopWebViewPolicy.ShouldUseNativeWebView(
            Environment.GetEnvironmentVariable("FUNNYARTS_USE_NATIVE_WEBVIEW"),
            Environment.GetEnvironmentVariable("FUNNYARTS_DISABLE_NATIVE_WEBVIEW"));
    }

    private static Control CreateWebView(Uri designerUri)
    {
        NativeWebView webView = new()
        {
            Source = designerUri,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        webView.EnvironmentRequested += OnWebViewEnvironmentRequested;

        return webView;
    }

    private static Control CreateFallbackPanel(Uri designerUri)
    {
        StackPanel panel = new()
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Width = 520,
            Spacing = 12,
        };

        panel.Children.Add(new TextBlock
        {
            Text = "桌面宿主已启动",
            FontSize = 24,
            FontWeight = FontWeight.SemiBold,
        });

        panel.Children.Add(new TextBlock
        {
            Text = "当前已显式关闭内嵌 WebView。设计器服务已经在本地启动，可以点击下面按钮使用系统浏览器打开。",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brushes.DimGray,
        });

        panel.Children.Add(new TextBlock
        {
            Text = designerUri.ToString(),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brushes.DimGray,
        });

        Button button = new()
        {
            Content = "打开设计器",
            Width = 128,
            Height = 36,
        };
        button.Click += (_, _) => OpenDesigner(designerUri);
        panel.Children.Add(button);

        panel.Children.Add(new TextBlock
        {
            Text = "重新启用内嵌设计器：移除 FUNNYARTS_DISABLE_NATIVE_WEBVIEW，或不要把 FUNNYARTS_USE_NATIVE_WEBVIEW 设为 0。",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brushes.DimGray,
            FontSize = 12,
        });

        return panel;
    }

    private static Border CreateStatusBar(Uri designerUri)
    {
        return new Border
        {
            Padding = new Thickness(12, 6),
            BorderThickness = new Thickness(0, 1, 0, 0),
            BorderBrush = Brushes.LightGray,
            Child = new TextBlock
            {
                Text = $"本地设计器：{designerUri}",
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
    }

    private static void OpenDesigner(Uri designerUri)
    {
        ProcessStartInfo startInfo = new()
        {
            FileName = designerUri.ToString(),
            UseShellExecute = true,
        };

        Process.Start(startInfo);
    }

    private static void OnWebViewEnvironmentRequested(object? sender, WebViewEnvironmentRequestedEventArgs e)
    {
        e.EnableDevTools = true;

        if (e is WindowsWebView2EnvironmentRequestedEventArgs windowsEnvironment)
        {
            // WebView2 会跨进程长期复用用户数据目录。以桌面程序集 MVID 隔离每个实际构建，
            // 可从根本上避免上一次异常中断留下的 WASM 缓存污染新版本；同一发布包的 MVID
            // 固定，因此正常重启仍会复用 Cookie、工作区布局等浏览器状态。
            string buildIdentity = typeof(MainWindow).Assembly.ManifestModule.ModuleVersionId.ToString("N");
            string localApplicationData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string userDataFolder = Path.Combine(
                localApplicationData,
                "FunnyArts",
                "ArtsReport",
                "WebView2Data",
                buildIdentity);

            Directory.CreateDirectory(userDataFolder);
            windowsEnvironment.UserDataFolder = userDataFolder;
        }
    }
}
