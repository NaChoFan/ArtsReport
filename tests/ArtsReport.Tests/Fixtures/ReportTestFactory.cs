using ArtsReport.Core;

namespace ArtsReport.Tests.Fixtures;

/// <summary>
/// 提供测试报表创建能力。
/// </summary>
internal static class ReportTestFactory
{
    /// <summary>
    /// 创建包含数据带、文本、图片和表格的测试报表。
    /// </summary>
    /// <returns>测试报表。</returns>
    public static ReportDocument CreateInvoiceReport()
    {
        ReportDocument report = new()
        {
            Name = "测试报表",
        };

        report.Parameters.Add(new ReportParameter
        {
            Name = "Title",
            DisplayName = "标题",
            DefaultValue = "销售明细",
        });

        report.DataSources.Add(new ReportDataSource
        {
            Name = "Items",
            Kind = ReportDataSourceKind.Json,
            Source = "[{\"Name\":\"铅笔\",\"Quantity\":2,\"Amount\":6.5},{\"Name\":\"本子\",\"Quantity\":1,\"Amount\":12}]",
        });

        ReportPage page = new()
        {
            Name = "Page1",
        };

        ReportBand header = new()
        {
            Name = "PageHeader1",
            Kind = ReportBandKind.PageHeader,
            Height = 18,
        };

        header.Components.Add(new TextObject
        {
            Name = "TitleText",
            Expression = "[Parameters.Title]",
            Left = 10,
            Top = 5,
            Width = 80,
            Height = 8,
        });

        ReportBand data = new()
        {
            Name = "Data1",
            Kind = ReportBandKind.Data,
            DataSourceName = "Items",
            Height = 24,
        };

        data.Components.Add(new TextObject
        {
            Name = "NameText",
            Expression = "[Fields.Name]",
            Left = 10,
            Top = 5,
            Width = 50,
            Height = 8,
        });

        data.Components.Add(new PictureObject
        {
            Name = "Picture1",
            Source = "logo.png",
            ShowErrorImage = true,
            Left = 65,
            Top = 3,
            Width = 20,
            Height = 16,
        });

        data.Components.Add(new TableObject
        {
            Name = "Table1",
            Left = 90,
            Top = 3,
            Width = 70,
            Height = 18,
            Rows =
            [
                new TableRow
                {
                    Cells =
                    [
                        new TableCell { Text = "数量" },
                        new TableCell { Expression = "[Fields.Quantity]" },
                    ],
                },
            ],
        });

        ReportBand footer = new()
        {
            Name = "PageFooter1",
            Kind = ReportBandKind.PageFooter,
            Height = 12,
        };

        footer.Components.Add(new TextObject
        {
            Name = "FooterText",
            Text = "Page Footer",
            Left = 10,
            Top = 2,
            Width = 50,
            Height = 8,
        });

        page.Bands.Add(header);
        page.Bands.Add(data);
        page.Bands.Add(footer);
        report.Pages.Add(page);

        return report;
    }
}
