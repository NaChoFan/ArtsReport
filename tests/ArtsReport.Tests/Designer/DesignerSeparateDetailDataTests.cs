using System.Text;
using System.Text.RegularExpressions;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer;

/// <summary>验证主稿和外部明细的数据作用域彼此独立，业务记录不能借模板持久化。</summary>
public sealed class DesignerSeparateDetailDataTests
{
    private const string Main = """
        <Report><ReportPage Name="Main"><ReportTitleBand Name="Title" Height="30">
          <TextObject Name="Open" Width="150" Height="30" Text="Open items" Hyperlink.Kind="DetailReport"
            Hyperlink.DetailReportName="items.frx" Hyperlink.Value="North" Hyperlink.ReportParameter="Pick"/>
        </ReportTitleBand></ReportPage></Report>
        """;
    private const string Detail = """
        <Report><Dictionary>
          <TableDataSource Name="Items" ReferenceName="Items" Enabled="true">
            <Column Name="Shop" DataType="System.String"/><Column Name="Kind" DataType="System.String"/>
          </TableDataSource>
          <Parameter Name="Pick" DataType="System.String"/>
        </Dictionary><ReportPage Name="Page">
          <DataBand Name="Rows" Height="25" DataSource="Items" Filter="[Items.Shop] == [Pick]">
            <TextObject Name="Field" Height="25" Width="210" Text="[Items.Kind]"/>
          </DataBand>
        </ReportPage></Report>
        """;
    private const string Records = """
        {"version":1,"dataSources":{"Items":[{"Shop":"North","Kind":"Green"},{"Shop":"South","Kind":"Blue"}]}}
        """;

    /// <summary>独立数据只能用于已登记的明细，点击后按来源值筛选，返回不添加数据源，换稿后撤销登记。</summary>
    /// <returns>完成异步登记、点击和返回的任务。</returns>
    [Fact]
    public async Task RegisteredDetailUsesItsOwnDictionaryAndExplicitRows()
    {
        var state = new DesignerState();
        await state.OpenTemplateWithPreviewDataAsync(Main, "main.frx", """{"version":1,"dataSources":{}}""");
        Assert.Null(state.ErrorMessage);
        await using var input = new MemoryStream(Encoding.UTF8.GetBytes(Detail));
        await state.RegisterMatrixDetailFileAsync("items.frx", input);
        await using var records = new MemoryStream(Encoding.UTF8.GetBytes(Records));
        await state.RegisterDetailDataAsync("items.frx", records);
        string html = await state.PreviewHtmlAsync();
        string token = Regex.Match(html, "data-ar-detail=\"([a-f0-9]{32})\"").Groups[1].Value;
        Assert.NotEmpty(token);
        await state.OpenMatrixDetailAsync(token);
        Assert.Null(state.ErrorMessage);
        Assert.Contains("Green", state.PreviewHtml);
        Assert.DoesNotContain("Blue", state.PreviewHtml);
        await state.BackFromMatrixDetailAsync();
        Assert.Empty(state.Report.DataSources);
        Assert.DoesNotContain("Green", state.PreviewHtml);
        await state.OpenTemplateWithPreviewDataAsync(Main, "other.frx", """{"version":1,"dataSources":{}}""");
        Assert.False(state.HasDetailTemplate("items.frx"));
    }
}
