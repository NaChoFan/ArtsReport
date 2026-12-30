using System.Text;
using System.Xml.Linq;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Integration;
using ArtsReport.Rendering;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Compatibility.Frx;

/// <summary>用自定义小表核对声明式输入、临时预览、保存重开和严格业务输出的边界。</summary>
public sealed class DialogInputTests
{
    private const string Template = """
        <Report><Dictionary><TableDataSource Name="Orders" Enabled="true">
          <Column Name="Id" DataType="System.Int32"/><Column Name="OrderDate" DataType="System.DateTime"/>
        </TableDataSource></Dictionary>
        <ReportPage Name="Page">
          <ReportTitleBand Name="Title" Height="28"><TextObject Name="Caption" Width="340" Height="24" Text="From=[Start.Text]"/></ReportTitleBand>
          <DataBand Name="Rows" DataSource="Orders" Height="28"><TextObject Name="Value" Width="240" Height="24" Text="Item=[Orders.Id]"/></DataBand>
        </ReportPage>
        <DialogPage Name="Form1" Text="订单范围">
          <LabelControl Name="TitleLabel" Text="起始订单号"/>
          <TextBoxControl Name="Start" Text="2" DataColumn="Orders.Id" FilterOperation="GreaterThanOrEqual"/>
          <DateTimePickerControl Name="Last" Value="2023-01-02" DataColumn="Orders.OrderDate" FilterOperation="LessThanOrEqual"/>
          <ButtonControl Name="Confirm" DialogResult="OK"/>
        </DialogPage></Report>
        """;
    private const string Orders = """
        [{"Id":1,"OrderDate":"2023-01-01"},{"Id":2,"OrderDate":"2023-01-02"},{"Id":3,"OrderDate":"2023-01-03"}]
        """;

    /// <summary>只显示有订单的客户，按关联名称多选，验证运行时与设计器显示同一批明细且保存不泄露选择。</summary>
    /// <returns>覆盖设计器与严格业务入口的运行检查。</returns>
    [Fact]
    public async Task CheckedItemsResolveParentColumnsAndStayTransient()
    {
        const string template = """
            <Report><Dictionary>
              <TableDataSource Name="Customers"><Column Name="Id" DataType="System.Int32"/><Column Name="Company" DataType="System.String"/></TableDataSource>
              <TableDataSource Name="Orders"><Column Name="CustomerId" DataType="System.Int32"/></TableDataSource>
              <Relation Name="CustomersOrders" ParentDataSource="Customers" ChildDataSource="Orders" ParentColumns="Id" ChildColumns="CustomerId" Enabled="true"/>
            </Dictionary>
            <DialogPage Name="Form1">
              <CheckedListBoxControl Name="Pick" DataColumn="Orders.Customers.Company"/>
              <ButtonControl Name="OK" DialogResult="OK"/>
            </DialogPage>
            <ReportPage Name="Page"><DataBand Name="Rows" DataSource="Orders" Height="26">
              <TextObject Name="Caption" Width="180" Height="24" Text="Client=[Orders.Customers.Company]"/>
            </DataBand></ReportPage></Report>
            """;
        const string customers = """[{"Id":1,"Company":"Alice"},{"Id":2,"Company":"Bob"},{"Id":3,"Company":"Chris"},{"Id":4,"Company":"Dan"}]""";
        const string orders = """[{"CustomerId":2},{"CustomerId":1},{"CustomerId":3},{"CustomerId":1}]""";
        var state = new DesignerState();
        await state.OpenTemplateWithPreviewDataAsync(template, "list.frx",
            """{"version":1,"dataSources":{"Orders":""" + orders + ",\"Customers\":" + customers + "}}");
        Assert.Null(state.ErrorMessage);
        Assert.Equal(new[] { "Bob", "Alice", "Chris" }, await state.GetDialogItemsAsync(state.Report.Dialogs.Single().Controls.First()));
        var choices = new Dictionary<string, string> { ["Pick.CheckedItems"] = "Alice\nChris" };
        string html = await state.PreviewHtmlWithInputsAsync(choices);
        Assert.Contains("Client=Alice", html);
        Assert.Contains("Client=Chris", html);
        Assert.DoesNotContain("Client=Bob", html);
        string none = await state.PreviewHtmlWithInputsAsync(new Dictionary<string, string> { ["Pick.CheckedItems"] = "" });
        Assert.Null(state.ErrorMessage);
        Assert.DoesNotContain("Client=", none);
        Assert.Contains("Client=Bob", await state.PreviewHtmlAsync());
        state.SetDialogDefaults(choices);
        Assert.DoesNotContain("Alice", await state.SaveTemplateAsync("list.frx"));
        using var report = new Report();
        await report.LoadContentAsync(template, "list.frx");
        report.RegisterJsonData("Customers", customers);
        report.RegisterJsonData("Orders", orders);
        report.SetParameter("Pick.CheckedItems", "Bob");
        string output = Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content);
        Assert.Contains("Client=Bob", output);
        Assert.DoesNotContain("Client=Alice", output);
        report.SetParameter("Pick.CheckedItems", Array.Empty<string>());
        string noSelection = Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content);
        Assert.DoesNotContain("Client=", noSelection);
    }

    /// <summary>运行数据只影响当次预览，明确设为默认值才进入模板，且支持撤销及 FRX 重开。</summary>
    /// <returns>调用设计器状态与预览渲染的任务。</returns>
    [Fact]
    public async Task InputIsTransientAndEditingDefaultCanBeUndone()
    {
        var state = new DesignerState();
        await state.OpenTemplateWithPreviewDataAsync(Template, "input.frx", """{"version":1,"dataSources":{"Orders":""" + Orders + "}}");
        Assert.Null(state.ErrorMessage);
        Assert.Empty(state.ImportDiagnostics);
        var values = new Dictionary<string, string> { ["Start.Text"] = "1" };
        string html = await state.PreviewHtmlWithInputsAsync(values);
        Assert.Contains("From=1", html);
        Assert.Contains("Item=1", html);
        Assert.Contains("Item=2", html);
        Assert.DoesNotContain("Item=3", html);
        Assert.DoesNotContain("Item=1", await state.PreviewHtmlAsync());
        Assert.False(state.HasUnsavedChanges);
        state.SetDialogDefaults(values);
        Assert.True(state.HasUnsavedChanges);
        string saved = await state.SaveTemplateAsync("input.frx");
        Assert.Equal("1", (string?)XElement.Parse(saved.TrimStart('\uFEFF')).Descendants("TextBoxControl").Single().Attribute("Text"));
        await state.UndoAsync();
        Assert.Equal("2", state.Report.Dialogs.Single().Controls[1].Get("Text"));
        await state.OpenTemplateAsync(saved, "input.frx");
        Assert.Equal("1", state.Report.Dialogs.Single().Controls[1].Get("Text"));
    }

    /// <summary>业务调用使用默认输入或按控件成员名覆盖，事件驱动的表单依旧拒绝不完整的导入。</summary>
    /// <returns>正式准备、HTML 输出和 PDF 编码的异步任务。</returns>
    [Fact]
    public async Task RuntimeValuesFilterRowsBeforeLayout()
    {
        using var report = new Report();
        await report.LoadContentAsync(Template, "input.frx");
        report.RegisterJsonData("Orders", Orders);
        string html = Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content);
        Assert.DoesNotContain("Item=1", html);
        Assert.Contains("Item=2", html);
        Assert.DoesNotContain("Item=3", html);
        report.SetParameter("Start.Text", "3");
        report.SetParameter("Last.Value", "2023-01-04");
        html = Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content);
        Assert.Contains("Item=3", html);
        Assert.DoesNotContain("Item=2", html);
        Assert.True((await report.RenderAsync(RenderFormat.Pdf)).Content.AsSpan().StartsWith("%PDF-"u8));
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() =>
            report.LoadContentAsync(Template.Replace("<DialogPage ", "<DialogPage LoadEvent=\"ReadCode\" "), "script.frx"));
    }
}
