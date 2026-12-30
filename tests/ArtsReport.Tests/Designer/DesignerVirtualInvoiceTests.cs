using System.Net;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer;

/// <summary>无源单据表头借用唯一同筛选明细的首行，嵌套明细独立计算合计。</summary>
public sealed class DesignerVirtualInvoiceTests
{
    private const string Template = """
        <Report>
          <Dictionary>
            <TableDataSource Name="Sales" ReferenceName="Sales" Enabled="true">
              <Column Name="Id" DataType="System.Int32"/>
              <Column Name="Company" DataType="System.String"/>
            </TableDataSource>
            <TableDataSource Name="Sale Lines" ReferenceName="Sale Lines" Enabled="true">
              <Column Name="SaleId" DataType="System.Int32"/>
              <Column Name="Product" DataType="System.String"/>
              <Column Name="Price" DataType="System.Decimal"/>
              <Column Name="Qty" DataType="System.Int32"/>
            </TableDataSource>
            <Relation Name="SaleToLines" ParentDataSource="Sales" ChildDataSource="Sale Lines"
                      ParentColumns="Id" ChildColumns="SaleId" Enabled="true"/>
            <Total Name="Net" Expression="[Sale Lines.Price] * [Sale Lines.Qty]" Evaluator="Lines" ResetAfterPrint="false"/>
          </Dictionary>
          <ReportPage Name="Invoice">
            <DataBand Name="Heading" Height="32" Filter="[Sale Lines.SaleId] == 72">
              <TextObject Name="Buyer" Width="240" Height="24" Text="Buyer-[Sale Lines.Sales.Company]"/>
              <DataBand Name="Lines" Height="28" DataSource="Sale Lines" Filter="[Sale Lines.SaleId] == 72">
                <TextObject Name="Description" Width="240" Height="24" Text="Item-[Sale Lines.Product]"/>
              </DataBand>
            </DataBand>
            <ReportSummaryBand Name="Summary" Height="24">
              <TextObject Name="TotalLabel" Width="240" Height="24" Text="Total-[Net]"/>
            </ReportSummaryBand>
          </ReportPage>
        </Report>
        """;

    private const string Data = """
        {"version":1,"dataSources":{
          "Sales":[{"Id":8,"Company":"Unrelated"},{"Id":72,"Company":"Selected"}],
          "Sale Lines":[
            {"SaleId":8,"Product":"Ignored","Price":60,"Qty":5},
            {"SaleId":72,"Product":"Ink","Price":9,"Qty":3},
            {"SaleId":72,"Product":"Pens","Price":3,"Qty":2}
          ]
        }}
        """;

    /// <summary>先放不匹配记录，确认表头关系使用筛选后的第一行，明细逐行计算且不重复累计。</summary>
    /// <param name="hasRows">选择实际存在或不存在的单号。</param>
    /// <returns>完成授权数据预览与字段断言的任务。</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MatchingDetailFilterSuppliesHeaderAndTotals(bool hasRows)
    {
        var state = new DesignerState();
        string template = hasRows ? Template : Template.Replace("== 72", "== 96", StringComparison.Ordinal);
        await state.OpenTemplateWithPreviewDataAsync(template, "order.frx", Data);
        Assert.Null(state.ErrorMessage);
        string html = WebUtility.HtmlDecode(await state.PreviewHtmlAsync());
        Assert.Null(state.ErrorMessage);
        Assert.Null(state.Report.Pages[0].Bands.First(b => b.Name == "Heading").DataSourceName);
        Assert.DoesNotContain("Unrelated", html);
        Assert.DoesNotContain("Ignored", html);
        if (hasRows)
        {
            Assert.Contains("Buyer-Selected", html);
            Assert.Contains("Item-Ink", html);
            Assert.Contains("Item-Pens", html);
            Assert.Contains("Total-33", html);
        }
        else
        {
            Assert.DoesNotContain("Buyer-Selected", html);
            Assert.DoesNotContain("Item-", html);
            Assert.Contains("Total-0", html);
        }
    }
}
