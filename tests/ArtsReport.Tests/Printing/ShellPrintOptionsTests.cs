using ArtsReport.Printing.Core;
using ArtsReport.Printing.Platform;

namespace ArtsReport.Tests.Printing;

/// <summary>只验证Shell选项前置门禁，不允许启动系统打印进程。</summary>
public sealed class ShellPrintOptionsTests
{
    /// <summary>默认选项不附加覆盖；这里只调用纯校验方法，绝不打印。</summary>
    [Fact]
    public void DefaultsAndBlankSelectorsNeedNoExplicitOverride()
    {
        WindowsShellPrintBackend.ValidateOptions(new());
        WindowsShellPrintBackend.ValidateOptions(new() { PrinterName = "测试队列", PageRange = " ", PaperName = "\t" });
    }

    /// <summary>所有不能落实的覆盖项逐一拒绝，消息不泄露业务文件路径或队列名。</summary>
    [Theory]
    [InlineData("Copies")]
    [InlineData("PageRange")]
    [InlineData("Duplex")]
    [InlineData("PaperName")]
    [InlineData("Orientation")]
    [InlineData("InvalidOrientation")]
    public void ExplicitUnsupportedOverridesAreRejected(string option)
    {
        PrintOptions options = option switch
        {
            "Copies" => new() { Copies = 2 },
            "PageRange" => new() { PageRange = "1-3" },
            "Duplex" => new() { Duplex = true },
            "PaperName" => new() { PaperName = "机密纸张名称" },
            "Orientation" => new() { Orientation = PrintOrientation.Landscape },
            _ => new() { Orientation = (PrintOrientation)999 },
        };
        PrintException error = Assert.Throws<PrintException>(() => WindowsShellPrintBackend.ValidateOptions(options));
        Assert.Contains(option == "InvalidOrientation" ? "Orientation" : option, error.Message);
        Assert.Contains("未启动", error.Message);
        Assert.DoesNotContain("机密纸张名称", error.Message);
    }

    /// <summary>组合覆盖一次返回全部字段，不让用户多次试打才能发现剩余不支持项。</summary>
    [Fact]
    public void CombinedOverridesListAllUnsupportedFields()
    {
        PrintException error = Assert.Throws<PrintException>(() => WindowsShellPrintBackend.ValidateOptions(new()
        {
            Copies = 2, PageRange = "1", Duplex = true, PaperName = "A4", Orientation = PrintOrientation.Portrait,
        }));
        foreach (string field in new[] { "Copies", "PageRange", "Duplex", "PaperName", "Orientation" })
            Assert.Contains(field, error.Message);
    }

    /// <summary>预取消在任何Shell操作之前结束；即便选项也非法，仍保留取消语义。</summary>
    [Fact]
    public async Task PreCanceledCallNeverReachesShell()
    {
        using CancellationTokenSource canceled = new();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new WindowsShellPrintBackend().PrintPdfAsync(
            new() { Options = new() { Copies = 2 } }, "不访问设备", canceled.Token));
    }
}
