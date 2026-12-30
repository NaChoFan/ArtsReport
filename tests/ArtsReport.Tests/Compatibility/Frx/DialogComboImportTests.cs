using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Compatibility.Frx;

/// <summary>用自建门店与库存字典验证普通下拉列表、单层级联和有损输入的严格诊断。</summary>
public sealed class DialogComboImportTests
{
    private const string Dictionary = """
        <Dictionary>
          <TableDataSource Name="Shop.Main">
            <Column Name="Id" DataType="System.Int32"/><Column Name="Title" DataType="System.String"/>
          </TableDataSource>
          <TableDataSource Name="Stock">
            <Column Name="StoreId" DataType="System.Int32"/><Column Name="Sku" DataType="System.String"/>
          </TableDataSource>
          <Relation Name="Inventory" ParentDataSource="Shop.Main" ParentColumns="Id" ChildDataSource="Stock" ChildColumns="StoreId" Enabled="true"/>
        </Dictionary>
        """;

    private const string Master = """<ComboBoxControl Name="Location" DataColumn="Shop.Main.Title" DetailControl="Product" DropDownStyle="DropDownList"/>""";
    private const string Detail = """<ComboBoxControl Name="Product" DataColumn="Stock.Sku" DropDownStyle="DropDownList"/>""";
    private const string Start = """<Report>""" + Dictionary + """<DialogPage Name="Choose"><ButtonControl Name="OK" DialogResult="OK"/>""";
    private const string End = "</DialogPage></Report>";
    private const string Cascade = Start + Master + Detail + End;

    /// <summary>明细控件在前也按当前的首个主项生成首个明细，过期缓存、其他门店和无匹配商品的主行都不能混进结果。</summary>
    /// <returns>模拟运行参数页加载及确认，验证预览内容与默认值隔离。</returns>
    [Fact]
    public async Task FirstActivePairUsesCurrentRowsAndHidesUnrelatedMasterHeaders()
    {
        string master = Master.Replace("/>", """ AutoFilter="false" ItemsText="Expired"/>""");
        string detail = Detail.Replace("/>", """ AutoFill="false" ItemsText="OldSku"/>""");
        string template = Start + detail + master + """
            </DialogPage><ReportPage Name="Page1">
            <DataBand Name="Shops" Height="32" DataSource="Shop.Main">
              <TextObject Name="Store" Width="200" Height="30" Text="Store=[Shop.Main.Id]"/>
              <DataBand Name="Goods" Height="32" DataSource="Stock">
                <TextObject Name="Item" Width="200" Height="30" Text="Item=[Stock.Sku]"/>
              </DataBand>
            </DataBand></ReportPage></Report>
            """;
        const string data = """
            {"version":1,"dataSources":{
              "Shop.Main":[{"Id":1,"Title":"West"},{"Id":2,"Title":"East"},{"Id":3,"Title":"West"}],
              "Stock":[{"StoreId":2,"Sku":"Red"},{"StoreId":1,"Sku":"Red"},{"StoreId":3,"Sku":"Blue"}]
            }}
            """;
        var state = new DesignerState();
        await state.OpenTemplateWithPreviewDataAsync(template, "choices.frx", data);
        Assert.Null(state.ErrorMessage);
        var values = new Dictionary<string, string>();
        var choices = await state.GetDialogChoicesAsync(Assert.Single(state.Report.Dialogs), values);
        Assert.Equal(["Red", "Blue"], choices["Product.Text"]);
        Assert.Equal("West", values["Location.Text"]);
        Assert.Equal("Red", values["Product.Text"]);
        string html = await state.PreviewHtmlWithInputsAsync(values);
        Assert.Null(state.ErrorMessage);
        Assert.Contains("Store=1", html);
        Assert.Contains("Item=Red", html);
        Assert.DoesNotContain("Store=2", html);
        Assert.DoesNotContain("Store=3", html);
        Assert.DoesNotContain("Item=Blue", html);
        Assert.False(state.HasUnsavedChanges);
    }

    /// <summary>主从控件可按任意顺序声明。支持设计器默认配置和原生保存的候选缓存、孤立默认事件名，原属性应可往返。</summary>
    /// <param name="native">是否模拟原生控件的候选缓存与自动填充选项。</param>
    /// <param name="reverse">是否先声明明细控件。</param>
    /// <returns>严格导入、保存和重开任务。</returns>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BoundPairRoundTrips(bool native, bool reverse)
    {
        string master = native ? Master.Replace("/>", """ AutoFilter="false" ItemsText="旧店名" SelectedIndexChangedEvent="Location_SelectedIndexChanged"/>""") : Master;
        string detail = native ? Detail.Replace("/>", """ AutoFill="false" ItemsText="旧商品"/>""") : Detail;
        var report = await ReadAsync(Start + (reverse ? detail + master : master + detail) + End);
        using var stream = new MemoryStream();
        await new FrxReportTemplateSerializer().WriteAsync(report, stream, new());
        var loaded = await ReadAsync(Encoding.UTF8.GetString(stream.ToArray()));
        var controls = Assert.Single(loaded.Dialogs).Controls;
        var parent = Assert.Single(controls, item => item.Name == "Location");
        var child = Assert.Single(controls, item => item.Name == "Product");
        Assert.Equal("Location.Text", parent.InputPath());
        Assert.Equal("Product", parent.Get("DetailControl"));
        Assert.Equal("Stock.Sku", child.Get("DataColumn"));
        Assert.Equal("Inventory", ReportDialogCascade.FindRelation(loaded, parent, child)?.Name);
        Assert.Equal(native ? "Location_SelectedIndexChanged" : null, parent.Get("SelectedIndexChangedEvent"));
        Assert.Equal(native ? "旧商品" : null, child.Get("ItemsText"));
        Assert.Empty(loaded.ScriptCode);
    }

    /// <summary>独立下拉只需显示字段，不要求存在父控件；内嵌 JSON 无字段声明时允许取数层推断。</summary>
    /// <returns>严格读取带字段和无字段声明的输入。</returns>
    [Fact]
    public async Task SingleComboAllowsDeclaredFieldAndInlineJson()
    {
        var report = await ReadAsync(Start + Detail + End);
        Assert.Equal("Product.Text", report.Dialogs.Single().Controls.Last().InputPath());
        var unlinked = await ReadAsync(Start + Detail.Replace("/>", " AutoFilter=\"false\"/>") + End);
        Assert.Equal("false", unlinked.Dialogs.Single().Controls.Last().Get("AutoFilter"));
        const string inline = """
            <Dictionary><BusinessObjectDataSource Name="Stock" ArtsReport.InlineJson='[{"Sku":"A"}]'/></Dictionary>
            """;
        var inferred = await ReadAsync(Start.Replace(Dictionary, inline) + Detail + End);
        Assert.Equal(ReportDataSourceKind.Json, Assert.Single(inferred.DataSources).Kind);
    }

    /// <summary>禁用的同向关系不参与候选，唯一启用的关系可以驱动级联。</summary>
    /// <returns>严格读取带历史禁用关系的模板。</returns>
    [Fact]
    public async Task DisabledRelationDoesNotCreateAmbiguity()
    {
        const string disabled = """
            <Relation Name="Retired" ParentDataSource="Shop.Main" ParentColumns="Id" ChildDataSource="Stock" ChildColumns="StoreId" Enabled="false"/>
            """;
        var report = await ReadAsync(Cascade.Replace("</Dictionary>", disabled + "</Dictionary>"));
        var inputs = Assert.Single(report.Dialogs).Controls;
        Assert.Equal("Inventory", ReportDialogCascade.FindRelation(report, inputs[1], inputs[2])?.Name);
    }

    /// <summary>空字段、禁用键、歧义关系、错误方向、非同页目标、环路及脚本不得静默降级成两个普通下拉。</summary>
    /// <param name="from">正确模板中的待替换片段。</param>
    /// <param name="to">造成行为无法还原的变体。</param>
    /// <returns>核实宽松导入的可定位警告和严格入口的异常。</returns>
    [Theory]
    [InlineData("DataColumn=\"Shop.Main.Title\"", "")]
    [InlineData("Stock.Sku", "Stock.Missing")]
    [InlineData("Name=\"Sku\"", "Name=\"Sku\" Enabled=\"false\"")]
    [InlineData("Name=\"StoreId\"", "Name=\"StoreId\" Enabled=\"false\"")]
    [InlineData("Name=\"Stock\"", "Name=\"Stock\" Enabled=\"false\"")]
    [InlineData("ParentColumns=\"Id\"", "ParentColumns=\"Missing\"")]
    [InlineData("ChildColumns=\"StoreId\"", "ChildColumns=\"StoreId,Sku\"")]
    [InlineData("Enabled=\"true\"", "Enabled=\"false\"")]
    [InlineData("ParentDataSource=\"Shop.Main\"", "ParentDataSource=\"Stock\"")]
    [InlineData("</Dictionary>", "<Relation Name=\"Another\" ParentDataSource=\"Shop.Main\" ParentColumns=\"Id\" ChildDataSource=\"Stock\" ChildColumns=\"StoreId\"/></Dictionary>")]
    [InlineData("DetailControl=\"Product\"", "DetailControl=\"Elsewhere\"")]
    [InlineData("DetailControl=\"Product\"", "DetailControl=\"product\"")]
    [InlineData("DetailControl=\"Product\"", "DetailControl=\"Location\"")]
    [InlineData("DetailControl=\"Product\"", "DetailControl=\"OK\"")]
    [InlineData("Name=\"Product\"", "Name=\"Product\" DetailControl=\"Location\"")]
    [InlineData("Name=\"Product\"", "Name=\"Product\" DetailControl=\"OK\"")]
    [InlineData(Detail, "</DialogPage><DialogPage Name=\"Other\"><ButtonControl Name=\"Apply\" DialogResult=\"OK\"/>" + Detail)]
    [InlineData(Detail, Detail + "<ComboBoxControl Name=\"Another\" DataColumn=\"Shop.Main.Title\" DetailControl=\"Product\"/>")]
    [InlineData(Detail, "")]
    [InlineData("Name=\"Location\"", "Name=\"Location\" AutoFill=\"false\"")]
    [InlineData("Name=\"Product\"", "Name=\"Product\" Items=\"custom\"")]
    [InlineData("Name=\"Product\"", "Name=\"Product\" ItemsText=\"custom\"")]
    [InlineData("Name=\"Product\"", "Name=\"Product\" AutoFilter=\"unknown\"")]
    [InlineData("Name=\"Location\"", "Name=\"Location\" SelectedIndexChangedEvent=\"Other\"")]
    [InlineData("Name=\"Product\"", "Name=\"Product\" SelectedIndexChangedEvent=\"Product_SelectedIndexChanged\"")]
    [InlineData("DropDownList", "DropDown")]
    [InlineData("<Report>", "<Report><ScriptText>void Hook() { }</ScriptText>")]
    public async Task InvalidCascadeIsDiagnosed(string from, string to)
    {
        string xml = Cascade.Replace(from, to);
        var options = new ReportLoadOptions();
        var report = await ReadAsync(xml, options);
        Assert.NotEmpty(report.Dialogs);
        var issue = Assert.Single(options.Diagnostics, item => item.Code == "FRX_DIALOG_INTERACTION_UNSUPPORTED");
        Assert.Contains("DialogPage[Choose]", issue.Path);
        Assert.True(issue.Line > 0);
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => ReadAsync(xml));
    }

    /// <summary>独立列表没有可供自动级联生成的候选缓存，拒绝手工条目和禁用自动填充的孤立控件。</summary>
    /// <param name="attribute">使单下拉不再完全由绑定数据驱动的属性。</param>
    /// <returns>严格导入失败检查。</returns>
    [Theory]
    [InlineData("ItemsText=\"A&#xD;&#xA;B\"")]
    [InlineData("AutoFill=\"false\"")]
    public async Task StandaloneCustomItemsAreRejected(string attribute)
    {
        string xml = Start + Detail.Replace("/>", " " + attribute + "/>") + End;
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => ReadAsync(xml));
    }

    /// <summary>按调用方选项读取内存 FRX，没有提供选项时默认严格模式。</summary>
    /// <param name="xml">本用例独立构造的模板。</param>
    /// <param name="options">接收诊断或触发严格拒绝的选项。</param>
    /// <returns>保留原下拉声明的报表。</returns>
    private static async Task<ReportDocument> ReadAsync(string xml, ReportLoadOptions? options = null)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        return await new FrxReportTemplateSerializer().ReadAsync(input, options ?? new() { RejectUnsupportedContent = true });
    }
}
