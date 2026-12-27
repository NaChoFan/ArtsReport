using ArtsReport.Printing.Core;
using ArtsReport.Printing.Platform;

namespace ArtsReport.Tests.Printing;

/// <summary>关闭或未实现的系统打印不能被业务系统误认为已经提交成功；测试绝不启动打印后端。</summary>
public sealed class PrintSubmissionTruthTests
{
    /// <summary>安全校验模式不提交任何打印任务，因此Success必须为false。</summary>
    [Fact]
    public async Task DisabledSystemPrintingCannotReturnSuccessfulSubmission()
    {
        string path = Path.GetTempFileName();
        try
        {
            var service = new PlatformPrintService(new() { EnableSystemPrinting = false });
            var result = await service.PrintAsync(new() { FilePath = path });
            Assert.False(result.Success); Assert.Contains("未", result.Message);
        }
        finally { File.Delete(path); }
    }

    /// <summary>未接入系统后端的内容类型不能返回成功；Image入口不触发Windows PDF Shell打印。</summary>
    [Fact]
    public async Task UnsupportedContentCannotReturnSuccessfulSubmission()
    {
        string path = Path.GetTempFileName();
        try
        {
            var service = new PlatformPrintService(new() { EnableSystemPrinting = true });
            var result = await service.PrintAsync(new() { FilePath = path, ContentKind = PrintJobContentKind.Image });
            Assert.False(result.Success);
        }
        finally { File.Delete(path); }
    }
}
