using System.Collections;
using System.Data;
using System.Reflection;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Integration;

namespace ArtsReport.Tests.Designer;

/// <summary>直接验证产品实际设计草稿入口的架构传递，不物化业务记录或仅检查中间模型。</summary>
public sealed class DesignerRegisteredSchemaTests
{
    /// <summary>空ADO表依然携带类型架构，进入WASM状态后可发现并插入字段。</summary>
    [Fact]
    public async Task EmptyDataTableSchemaReachesDesigner()
    {
        using Report report = await Report.FromStringAsync("{\"pages\":[{\"bands\":[{\"kind\":\"Data\",\"height\":30}]}]}");
        using DataTable table = new("Rows");
        table.Columns.Add("Amount", typeof(decimal));
        table.Columns.Add("Name", typeof(string));
        report.RegisterData(table, "Rows");
        var source = Assert.Single(report.Document.DataSources);
        Assert.False(source.Enabled);
        source.Enabled = true; // 启用必须由可信宿主明确决定，设计器不能擅自启用所有注册源。
        DesignerState state = await OpenActualDraftAsync(report);
        var opened = Assert.Single(state.Report.DataSources);
        Assert.Equal("System.Decimal", opened.Fields.Single(field => field.Name == "Amount").DataType);
        Assert.Contains(DesignerExpressionCatalog.Build(state.Report, opened.Name), item => item.Snippet == "[Rows.Amount]");
        var band = state.Report.Pages[0].Bands.Single();
        state.SelectBand(band);
        state.AddDataFieldText(opened, opened.Fields[0]);
        Assert.Equal(opened.Name, band.DataSourceName);
        Assert.Empty(table.Rows);
    }

    /// <summary>有记录但getter拒绝读取的业务源也只传架构；空类型集合具有相同字段。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TypedSchemaReachesDesignerWithoutReadingProperties(bool empty)
    {
        using Report report = await Report.FromStringAsync("{\"pages\":[{}]}");
        SchemaOnlyRow[] rows = empty ? [] : [new()];
        report.RegisterData((IEnumerable)rows, "Rows");
        report.Document.DataSources.Single().Enabled = true;
        DesignerState state = await OpenActualDraftAsync(report);
        var source = Assert.Single(state.Report.DataSources);
        Assert.Contains(source.Fields, field => field.Name == "Amount" && field.DataType == "System.Decimal");
        Assert.Contains(DesignerExpressionCatalog.Build(state.Report, source.Name), item => item.Snippet == "[Rows.Amount]");
    }

    // 反射只在测试调用产品内部草稿入口；不扩大正式API或伪造一份不同序列化路径。
    /// <summary>读取实际产品草稿并由真实WASM状态解析，供同组注册测试共享。</summary>
    internal static async Task<DesignerState> OpenActualDraftAsync(Report report)
    {
        var method = typeof(Report).GetMethod("GetDesignerTemplateContentAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        string content = await (Task<string>)method.Invoke(report, [CancellationToken.None])!;
        DesignerState state = new();
        await state.OpenTemplateAsync(content, "report.artsreport.json");
        Assert.Null(state.ErrorMessage);
        return state;
    }

    /// <summary>模拟只允许设计期发现类型而不允许读取业务值的行。</summary>
    public sealed class SchemaOnlyRow
    {
        /// <summary>如果设计草稿误物化行，本getter立即使测试失败。</summary>
        public decimal Amount => throw new InvalidOperationException("设计期不得读取业务值。");
    }
}
