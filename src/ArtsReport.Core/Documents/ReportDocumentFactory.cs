namespace ArtsReport.Core;

/// <summary>创建产品统一的空白模板模型，不注册业务数据、不执行脚本或创建窗口。</summary>
public static class ReportDocumentFactory
{
    /// <summary>创建A4默认页面与页眉、数据、页脚空带；每次返回独立对象，供桌面与WASM新建共用。</summary>
    /// <returns>不含示例业务数据的可编辑模板。</returns>
    public static ReportDocument CreateBlank() => new()
    {
        Pages = [new ReportPage
        {
            Bands =
            [
                new ReportBand { Name = "PageHeader1", Kind = ReportBandKind.PageHeader, Height = 18 },
                new ReportBand { Name = "Data1", Kind = ReportBandKind.Data, Height = 55 },
                new ReportBand { Name = "PageFooter1", Kind = ReportBandKind.PageFooter, Height = 14 },
            ],
        }],
    };
}
