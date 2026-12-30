using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Printing;

/// <summary>仅通过内存模板核对默认打印机的持久化，不枚举或访问真实队列。</summary>
public sealed class ReportPrinterTemplateTests
{
    private static readonly ReportTemplateService Templates = FastReportTemplateServiceFactory.Create();

    /// <summary>打印机名称按原文往返，清空后移除对应字段，旧模板仍不指定队列。</summary>
    /// <param name="fileName">用于选择序列化器的模板文件名。</param>
    /// <param name="field">该格式约定的打印机字段。</param>
    [Theory]
    [InlineData("report.artsreport.json", "defaultPrinterName")]
    [InlineData("report.artsreport.xml", "DefaultPrinterName")]
    [InlineData("report.frx", "PrintSettings.Printer")]
    public async Task DefaultPrinterRoundTripsAndCanBeCleared(string fileName, string field)
    {
        const string printer = @"\\server\门诊 & 住院 [A4]";
        var model = new ReportDocument { DefaultPrinterName = printer };
        using var saved = new MemoryStream();
        await Templates.SaveAsync(saved, fileName, model);
        string text = Encoding.UTF8.GetString(saved.ToArray());
        Assert.Contains(field, text);
        if (fileName == "report.frx") Assert.Contains("PrintSettings.SavePrinterWithReport=\"true\"", text);
        saved.Position = 0;
        var reopened = await Templates.LoadAsync(saved, fileName);
        Assert.Equal(printer, reopened.DefaultPrinterName);

        reopened.DefaultPrinterName = "  ";
        using var cleared = new MemoryStream();
        await Templates.SaveAsync(cleared, fileName, reopened);
        string empty = Encoding.UTF8.GetString(cleared.ToArray());
        Assert.DoesNotContain(field, empty);
        Assert.DoesNotContain("PrintSettings.SavePrinterWithReport", empty);
        cleared.Position = 0;
        Assert.Null((await Templates.LoadAsync(cleared, fileName)).DefaultPrinterName);
    }

    /// <summary>导入仅含队列名的历史模板，明确禁用保存的模板不沿用残留队列。</summary>
    /// <param name="flag">FRX 根节点中可选的保存标志。</param>
    /// <param name="expected">导入后的队列名。</param>
    [Theory]
    [InlineData("", "票据")]
    [InlineData("PrintSettings.SavePrinterWithReport='True'", "票据")]
    [InlineData("PrintSettings.SavePrinterWithReport='False'", null)]
    [InlineData("PrintSettings.SavePrinterWithReport='0'", null)]
    [InlineData("PrintSettings.SavePrinterWithReport='invalid'", null)]
    public async Task FrxHonorsPrinterPersistence(string flag, string? expected)
    {
        var report = await Templates.LoadFromStringAsync($"<Report {flag} PrintSettings.Printer='票据' />", "report.frx");
        Assert.Equal(expected, report.DefaultPrinterName);
    }
}
