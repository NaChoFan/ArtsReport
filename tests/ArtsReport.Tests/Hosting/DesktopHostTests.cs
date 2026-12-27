using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using ArtsReport.Desktop.Hosting;
using ArtsReport.Desktop.Views;
using ArtsReport.Tests.Fixtures;

namespace ArtsReport.Tests.Hosting;

/// <summary>
/// 包含桌面宿主测试。
/// </summary>
public sealed class DesktopHostTests
{
    /// <summary>
    /// 验证启动清单声明的原生 WASM 哈希与实际文件一致，防止增量构建残留把不同 SDK
    /// 生成的 <c>blazor.boot.json</c> 和 <c>dotnet.native.wasm</c> 混在同一发布目录。
    /// </summary>
    [Fact]
    public void WebAssemblyBootManifestMatchesNativeRuntimeHash()
    {
        string frameworkRoot = Path.Combine(ResolveDesignerRuntimeRoot(RepositoryPaths.SourceRoot()), "_framework");
        string manifestPath = Path.Combine(frameworkRoot, "blazor.boot.json");
        string runtimePath = Path.Combine(frameworkRoot, "dotnet.native.wasm");
        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
        string declaredHash = manifest.RootElement
            .GetProperty("resources")
            .GetProperty("wasmNative")
            .GetProperty("dotnet.native.wasm")
            .GetString()!;
        string actualHash = "sha256-" + Convert.ToBase64String(SHA256.HashData(File.ReadAllBytes(runtimePath)));

        Assert.Equal(declaredHash, actualHash);
    }

    /// <summary>
    /// 验证正式桌面设计器默认启用内嵌 WebView，同时保留明确、可测试的外部浏览器降级开关。
    /// </summary>
    /// <param name="legacyPreference">旧版启用变量。</param>
    /// <param name="disablePreference">显式禁用变量。</param>
    /// <param name="expected">期望是否启用内嵌 WebView。</param>
    [Theory]
    [InlineData(null, null, true)]
    [InlineData("1", null, true)]
    [InlineData("0", null, false)]
    [InlineData("1", "1", false)]
    public void DesktopWebViewPolicyUsesNativeDesignerByDefault(
        string? legacyPreference,
        string? disablePreference,
        bool expected)
    {
        Assert.Equal(expected, DesktopWebViewPolicy.ShouldUseNativeWebView(legacyPreference, disablePreference));
    }

    /// <summary>
    /// 验证本地设计器宿主会跳过已占用端口。
    /// </summary>
    [Fact]
    public void LocalDesignerHostSkipsOccupiedPort()
    {
        int occupiedPort = 17960;
        using TcpListener listener = new(IPAddress.Loopback, occupiedPort);
        listener.Start();

        int selectedPort = LocalDesignerHost.FindAvailablePort(occupiedPort, 2);

        Assert.Equal(occupiedPort + 1, selectedPort);
    }

    /// <summary>
    /// 验证本地设计器宿主在端口耗尽时返回中文错误。
    /// </summary>
    [Fact]
    public void LocalDesignerHostReportsPortExhaustion()
    {
        int occupiedPort = 17970;
        using TcpListener listener = new(IPAddress.Loopback, occupiedPort);
        listener.Start();

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => LocalDesignerHost.FindAvailablePort(occupiedPort, 1));

        Assert.Contains("本地设计器无法找到可用端口", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// 验证桌面运行时会记录本地设计器启动失败信息。
    /// </summary>
    [Fact]
    public void DesignerDesktopRuntimeRecordsStartupError()
    {
        DesignerDesktopRuntime.Reset();

        DesignerDesktopRuntime.SetStartupError(new InvalidOperationException("端口不可用"));

        Assert.Null(DesignerDesktopRuntime.Host);
        Assert.Equal("本地设计器服务启动失败：端口不可用", DesignerDesktopRuntime.StartupError);

        DesignerDesktopRuntime.Reset();
    }

    /// <summary>验证桌面运行时停止宿主后会清空共享引用，重复停止也保持幂等。</summary>
    [Fact]
    public async Task DesignerDesktopRuntimeStopWithoutHostIsIdempotent()
    {
        DesignerDesktopRuntime.Reset();

        await DesignerDesktopRuntime.StopHostAsync();
        await DesignerDesktopRuntime.StopHostAsync();

        Assert.Null(DesignerDesktopRuntime.Host);
    }

    /// <summary>验证停止桌面运行时会真正关闭本地 HTTP 宿主，而不只是清空引用。</summary>
    [Fact]
    public async Task DesignerDesktopRuntimeStopsRunningLocalHost()
    {
        DesignerDesktopRuntime.Reset();
        DesignerDesktopRuntime.Host = await LocalDesignerHost.StartAsync();
        Uri healthUri = new(DesignerDesktopRuntime.Host.DesignerUri, "health");
        using HttpClient client = new();
        Assert.Contains("\"status\":\"ok\"", await client.GetStringAsync(healthUri), StringComparison.Ordinal);

        await DesignerDesktopRuntime.StopHostAsync();

        Assert.Null(DesignerDesktopRuntime.Host);
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => client.GetStringAsync(healthUri));
    }

    /// <summary>
    /// 验证本地设计器宿主提供健康检查端点。
    /// </summary>
    [Fact]
    public async Task LocalDesignerHostProvidesHealthEndpoint()
    {
        await using LocalDesignerHost host = await LocalDesignerHost.StartAsync();
        using HttpClient client = new();

        string health = await client.GetStringAsync(new Uri(host.DesignerUri, "health"));

        Assert.Contains("\"status\":\"ok\"", health, StringComparison.Ordinal);
        Assert.Contains(host.DesignerUri.ToString(), health, StringComparison.Ordinal);
    }

    /// <summary>
    /// 验证桌面 WebView 获取设计器入口和 Pointer 桥接脚本时不会复用旧缓存。
    /// </summary>
    [Fact]
    public async Task LocalDesignerHostDisablesCacheForMutableDesignerAssets()
    {
        string designerWebRoot = Path.GetFullPath(Path.Combine(
            RepositoryPaths.SourceRoot(),
            "src", "ArtsReport.Designer.WebAssembly", "wwwroot"));
        await using LocalDesignerHost host = await LocalDesignerHost.StartAsync(designerWebRoot);
        using HttpClient client = new();

        using HttpResponseMessage index = await client.GetAsync(host.DesignerUri);
        using HttpResponseMessage pointerBridge = await client.GetAsync(new Uri(host.DesignerUri, "designer.js"));

        Assert.Equal(HttpStatusCode.OK, index.StatusCode);
        Assert.Equal(HttpStatusCode.OK, pointerBridge.StatusCode);
        Assert.Contains("no-store", index.Headers.CacheControl?.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("no-store", pointerBridge.Headers.CacheControl?.ToString(), StringComparison.OrdinalIgnoreCase);
        string servedIndex = await index.Content.ReadAsStringAsync();
        // 缓存回归核对本次实际源文件，版本升级后也不能返回上次入口；不把发行日期写死在测试中。
        Assert.Equal(await File.ReadAllTextAsync(Path.Combine(designerWebRoot, "index.html")), servedIndex);
        Assert.Matches("artsreport-designer-build\" content=\"[0-9]{8}\\.[0-9]+\"", servedIndex);
        using HttpResponseMessage classicTheme = await client.GetAsync(new Uri(host.DesignerUri, "css/classic-designer.css"));
        Assert.Equal(HttpStatusCode.OK, classicTheme.StatusCode);
        Assert.Contains("no-store", classicTheme.Headers.CacheControl?.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains(".classic-designer", await classicTheme.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        using HttpResponseMessage fileBridge = await client.GetAsync(new Uri(host.DesignerUri, "template-files.js"));
        Assert.Equal(HttpStatusCode.OK, fileBridge.StatusCode);
        Assert.Contains("no-store", fileBridge.Headers.CacheControl?.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("window.artsReportFiles", await fileBridge.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        using HttpResponseMessage rasterBridge = await client.GetAsync(new Uri(host.DesignerUri, "raster-export.js"));
        Assert.Equal(HttpStatusCode.OK, rasterBridge.StatusCode);
        Assert.Contains("no-store", rasterBridge.Headers.CacheControl?.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("window.artsReportRaster", await rasterBridge.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        using HttpResponseMessage measurementBridge = await client.GetAsync(new Uri(host.DesignerUri, "text-measurement.js"));
        using HttpResponseMessage hostBridge = await client.GetAsync(new Uri(host.DesignerUri, "host-bridge.js"));
        Assert.Equal(HttpStatusCode.OK, hostBridge.StatusCode);
        Assert.Contains("no-store", hostBridge.Headers.CacheControl?.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.OK, measurementBridge.StatusCode);
        Assert.Contains("no-store", measurementBridge.Headers.CacheControl?.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("window.artsReportText", await measurementBridge.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    /// <summary>验证本地 WebView 获取同名 WASM 与程序集时强制使用当前构建，避免新旧资源混装后交互失效。</summary>
    [Fact]
    public async Task LocalDesignerHostDisablesCacheForWebAssemblyRuntimeAssets()
    {
        // 必须使用构建后的完整 wwwroot；源码目录不含 _framework，若误用源码目录，
        // fallback HTML 会把缺失的 WASM 请求伪装成 200 text/html，无法证明真实运行资源策略。
        string repositoryRoot = RepositoryPaths.SourceRoot();
        string sourceRoot = Path.Combine(repositoryRoot, "src", "ArtsReport.Designer.WebAssembly", "wwwroot");
        string frameworkRoot = ResolveDesignerRuntimeRoot(repositoryRoot);
        Assert.True(File.Exists(Path.Combine(frameworkRoot, "_framework", "dotnet.native.wasm")), frameworkRoot);
        await using LocalDesignerHost host = await LocalDesignerHost.StartAsync(sourceRoot, frameworkRoot);
        using HttpClient client = new();

        using HttpResponseMessage wasm = await client.GetAsync(
            new Uri(host.DesignerUri, "_framework/dotnet.native.wasm"),
            HttpCompletionOption.ResponseHeadersRead);

        Assert.Equal(HttpStatusCode.OK, wasm.StatusCode);
        string? mediaType = wasm.Content.Headers.ContentType?.MediaType;
        Assert.True(string.Equals("application/wasm", mediaType, StringComparison.Ordinal),
            $"实际类型：{mediaType}；响应：{await wasm.Content.ReadAsStringAsync()}");
        Assert.Contains("no-store", wasm.Headers.CacheControl?.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>优先验证当前artifacts构建的同级WASM产物，再兼容默认输出；不能以源码HTML替代缺失的运行资源。</summary>
    private static string ResolveDesignerRuntimeRoot(string repositoryRoot)
    {
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Name;
        string artifactsRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..",
            "ArtsReport.Designer.WebAssembly", configuration, "wwwroot"));
        // 默认输出也必须匹配本轮测试配置。旧版固定Debug在已审核回收Debug后误报，且会把Release测试绑定到历史产物。
        string buildConfiguration = typeof(DesktopHostTests).Assembly
            .GetCustomAttribute<System.Reflection.AssemblyConfigurationAttribute>()?.Configuration
            ?? throw new InvalidOperationException("当前测试程序集缺少构建配置，不能猜测WASM来源。");
        string defaultRoot = Path.Combine(repositoryRoot, "src", "ArtsReport.Designer.WebAssembly", "bin", buildConfiguration, "net8.0", "wwwroot");
        // 项目相对 OutputPath 会让测试和设计器分别写入各自项目下相同的子目录，优先验证同一次构建。
        string testRoot = Path.Combine(repositoryRoot, "tests", "ArtsReport.Tests");
        string relative = Path.GetRelativePath(testRoot, AppContext.BaseDirectory);
        string[] candidates = relative.StartsWith("bin" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? [Path.Combine(repositoryRoot, "src", "ArtsReport.Designer.WebAssembly", relative, "wwwroot"), artifactsRoot]
            : [artifactsRoot, defaultRoot];
        foreach (string root in candidates)
            if (File.Exists(Path.Combine(root, "_framework", "blazor.boot.json"))
                && File.Exists(Path.Combine(root, "_framework", "dotnet.native.wasm"))) return root;
        throw new DirectoryNotFoundException("找不到当前构建的完整设计器WASM资源，请先构建设计器项目。");
    }
}
