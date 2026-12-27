using System.Text;
using ArtsReport.Core;
using ArtsReport.Printing.Native;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Serialization;

/// <summary>为Native AOT XML失败探针提供普通JIT基线，不能以此测试通过宣称AOT已兼容。</summary>
public sealed class NativeXmlFixtureTests
{
    /// <summary>固定样本确实是既有XmlSerializer格式，参数和组件不是为绕过AOT错误而删除。</summary>
    [Fact]
    public async Task XmlProbeHasValidJitBaseline()
    {
        await using FileStream input = File.OpenRead(FixturePath());
        ReportDocument report = await new XmlReportTemplateSerializer().ReadAsync(input, new());
        Assert.Equal("XML模板默认标题", Assert.Single(report.Parameters).DefaultValue);
        TextObject text = Assert.IsType<TextObject>(Assert.Single(Assert.Single(Assert.Single(report.Pages).Bands).Components));
        Assert.Equal("[Parameters.Caption]", text.Expression);
        Assert.Equal(150, text.Width);
    }

    /// <summary>同一XML样本可在离线托管Native入口生成预览；真实AOT探针另行执行，不能混淆宿主。</summary>
    [Fact]
    public void XmlProbeRendersThroughManagedNativeEntry()
    {
        string path = Path.Combine(Path.GetTempPath(), $"native-xml-jit-{Guid.NewGuid():N}.html");
        nint template = System.Runtime.InteropServices.Marshal.StringToCoTaskMemUTF8(File.ReadAllText(FixturePath(), Encoding.UTF8));
        nint output = System.Runtime.InteropServices.Marshal.StringToCoTaskMemUTF8(path);
        nint options = System.Runtime.InteropServices.Marshal.StringToCoTaskMemUTF8("{\"templateFileName\":\"probe.artsreport.xml\",\"parameters\":{\"Caption\":\"托管XML探针\"}}");
        try
        {
            Assert.Equal(NativeResultCode.Success, NativePrintApi.RenderPreviewHtmlForManaged(template, 0, output, options));
            Assert.Contains("托管XML探针", File.ReadAllText(path), StringComparison.Ordinal);
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.FreeCoTaskMem(template);
            System.Runtime.InteropServices.Marshal.FreeCoTaskMem(output);
            System.Runtime.InteropServices.Marshal.FreeCoTaskMem(options);
            File.Delete(path);
        }
    }

    private static string FixturePath()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string path = Path.Combine(directory.FullName, "samples", "templates", "native-aot-basic.artsreport.xml");
            if (File.Exists(path)) return path;
        }
        throw new InvalidOperationException("找不到Native XML回归样本。");
    }
}
