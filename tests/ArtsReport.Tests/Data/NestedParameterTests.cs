using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Data;

/// <summary>真实参数父子、运行覆盖和三格式保存重开，不把同名叶子摊平成同一个参数。</summary>
public sealed class NestedParameterTests
{
    private const string Template = """
        {"parameters":[{"name":"凭证","defaultValue":"父值","parameters":[
          {"name":"收费","parameters":[{"name":"金额","dataType":"Decimal","defaultValue":"17.00"}]},
          {"name":"科室","parameters":[{"name":"金额","defaultValue":"科室值"}]}]}],
        "pages":[{"bands":[{"kind":"ReportTitle","height":8,"components":[
          {"$type":"text","width":75,"height":6,"text":"[Parameters.凭证]|[Parameters.凭证.收费.金额]|[Parameters.凭证.科室.金额]"}]}]}]}
        """;

    /// <summary>多棵参数树按根节点和子节点的声明顺序先序遍历。</summary>
    [Fact]
    public void EnumeratePreservesRootAndChildOrder()
    {
        ReportParameter[] roots =
        [
            new() { Name = "A", Parameters = [new() { Name = "X" }, new() { Name = "Y" }] },
            new() { Name = "B", Parameters = [new() { Name = "Z" }] }
        ];

        var names = ReportParameterTree.Enumerate(roots).Select(entry => entry.FullName);

        Assert.Equal(["A", "A.X", "A.Y", "B", "B.Z"], names);
    }

    /// <summary>父与子各有值、同名叶子隔离、Decimal/null覆盖、冻结布局及新实例默认值三格式一致。</summary>
    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("frx")]
    public async Task HierarchyRoundTripsAndOverridesRemainRuntimeOnly(string extension)
    {
        using Report report = await Report.FromStringAsync(Template);
        var leaf = report.GetParameter("凭证.收费.金额");
        Assert.Same(report.Document.Parameters[0].Parameters[0].Parameters[0], leaf);
        Assert.Null(report.GetParameter("金额")); Assert.Equal(17.00m, Assert.IsType<decimal>(report.GetParameterValue("凭证.收费.金额")));
        report.SetParameterValue("凭证.收费.金额", 12.50m);
        report.SetParameterValue("凭证.科室.金额", null);
        Assert.Equal(12.50m, report.GetParameterValue("凭证.收费.金额")); Assert.Null(report.GetParameterValue("凭证.科室.金额"));
        Assert.Equal("父值|12.50|", Text(await report.PrepareAsync()));
        byte[] frozen = (await report.RenderPreparedAsync(RenderFormat.Csv)).Content;
        string saved = await report.SaveToStringAsync("nested." + extension);
        Assert.DoesNotContain("12.50", saved); Assert.Contains("17.00", saved);
        await report.LoadFromStringAsync(saved, "nested." + extension);
        Assert.Equal(frozen, (await report.RenderPreparedAsync(RenderFormat.Csv)).Content);
        Assert.Equal("父值|12.50|", Text(await report.PrepareAsync()));
        using Report fresh = await Report.FromStringAsync(saved, "nested." + extension);
        Assert.Equal(2, fresh.GetParameter("凭证")!.Parameters.Count);
        Assert.Equal(17.00m, Assert.IsType<decimal>(fresh.GetParameterValue("凭证.收费.金额")));
        Assert.Equal("科室值", fresh.GetParameterValue("凭证.科室.金额"));
    }

    /// <summary>原生嵌套FRX参数按祖先链映射，查询参数不进入报表参数树，父节点本身仍可打印。</summary>
    [Fact]
    public async Task NativeFrxPreservesParentsAndExcludesSqlParameters()
    {
        const string native = """
            <Report><Dictionary>
              <Parameter Name="Voucher" Expression="ROOT"><Parameter Name="Fee"><Parameter Name="Amount" DataType="System.Decimal" Expression="17.00"/></Parameter></Parameter>
              <TableDataSource Name="Query" Enabled="false"><Parameter Name="@SqlOnly" Expression="[Voucher.Fee.Amount]"/></TableDataSource>
            </Dictionary><ReportPage Name="P"><ReportTitleBand Name="Title" Height="30.24">
              <TextObject Name="Text" Text="[Voucher]|[Voucher.Fee.Amount]" Width="260" Height="22.68"/>
            </ReportTitleBand></ReportPage></Report>
            """;
        using Report report = await Report.FromStringAsync(native, "native.frx");
        Assert.Single(report.Document.Parameters); Assert.Null(report.GetParameter("@SqlOnly"));
        Assert.Equal("[Parameters.Voucher.Fee.Amount]", Assert.Single(report.Document.FindDataSource("Query")!.Parameters).Expression);
        Assert.Equal(17.00m, Assert.IsType<decimal>(report.GetParameterValue("voucher.fee.amount")));
        report.SetParameterValue("Voucher.Fee.Amount", 13.50m);
        Assert.Equal("ROOT|13.50", Text(await report.PrepareAsync()));
    }

    /// <summary>未知路径补齐真正节点，大小写查询复用定义，父参数值不会被设置子参数覆盖。</summary>
    [Fact]
    public async Task SetterBuildsTreeAndKeepsParentValue()
    {
        using Report report = await Report.FromStringAsync("{\"pages\":[]}");
        report.SetParameterValue("Voucher.Fee.Amount", 9.25m);
        report.SetParameterValue("voucher", "parent");
        Assert.Single(report.Document.Parameters);
        Assert.Equal("Voucher", report.Document.Parameters[0].Name);
        Assert.Equal("Fee", report.GetParameter("Voucher")!.Parameters[0].Name);
        Assert.Equal(9.25m, report.GetVariableValue("VOUCHER.FEE.AMOUNT"));
        Assert.Equal("parent", report.GetParameterValue("Voucher"));
        Assert.Null(report.GetParameter("Voucher.Fee.Amount")!.DefaultValue);
        Assert.Same(report.GetParameter("Voucher.Fee.Amount"), report.FindObject("voucher.fee.amount"));
    }

    /// <summary>旧平面点号名先复用而不隐式拆分，也可在其节点上新增子定义。</summary>
    [Fact]
    public async Task LegacyDottedRootIsPreserved()
    {
        using Report report = await Report.FromStringAsync("{\"pages\":[]}");
        ReportParameter legacy = new() { Name = "Voucher.Fee", DefaultValue = "legacy" };
        report.Document.Parameters.Add(legacy);
        report.SetParameterValue("voucher.fee", "override");
        report.SetParameterValue("Voucher.Fee.Amount", 2m);
        Assert.Single(report.Document.Parameters); Assert.Same(legacy, report.GetParameter("Voucher.Fee"));
        Assert.Single(legacy.Parameters); Assert.Equal(2m, report.GetParameterValue("Voucher.Fee.Amount"));
        Assert.Equal("legacy", legacy.DefaultValue);
    }

    /// <summary>坏路径不能留下半棵树，显式输入中的空段不会被修剪后错误指向别的参数。</summary>
    [Theory]
    [InlineData(".A")]
    [InlineData("A.")]
    [InlineData("A..B")]
    [InlineData("A. .B")]
    public async Task InvalidNewPathsAreAtomic(string name)
    {
        using Report report = await Report.FromStringAsync("{\"pages\":[]}");
        Assert.Throws<ArgumentException>(() => report.SetParameterValue(name, 1));
        Assert.Empty(report.Document.Parameters);
    }

    /// <summary>循环、共享、平面/树路径冲突以及同级大小写重名不能进入运行参数包。</summary>
    [Theory]
    [InlineData("cycle")]
    [InlineData("shared")]
    [InlineData("collision")]
    [InlineData("duplicate")]
    public void InvalidTreesFailBeforeEnumerationProducesValues(string kind)
    {
        ReportParameter root = new() { Name = "A" }, child = new() { Name = "B" };
        root.Parameters.Add(child); List<ReportParameter> parameters = [root];
        if (kind == "cycle") child.Parameters.Add(root);
        if (kind == "shared") parameters.Add(child);
        if (kind == "collision") parameters.Add(new() { Name = "a.b" });
        if (kind == "duplicate") root.Parameters.Add(new() { Name = "b" });
        Assert.Throws<InvalidOperationException>(() => ReportParameterBag.FromDefinitions(parameters));
    }

    /// <summary>无效树在写流前拒绝，调用方流与其原字节保留；直接FRX写入也不得递归循环。</summary>
    [Fact]
    public async Task InvalidSaveDoesNotWriteAndDirectFrxDoesNotRecurse()
    {
        using Report report = await Report.FromStringAsync("{\"pages\":[]}");
        ReportParameter root = new() { Name = "A" }; root.Parameters.Add(root); report.Document.Parameters.Add(root);
        using MemoryStream stream = new(); await stream.WriteAsync("sentinel"u8.ToArray());
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => report.SaveAsync(stream, "bad.frx"));
        Assert.Equal("sentinel", Encoding.UTF8.GetString(stream.ToArray())); Assert.True(stream.CanRead);
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().WriteAsync(report.Document, stream, new()));
        Assert.Equal("sentinel", Encoding.UTF8.GetString(stream.ToArray()));
    }

    /// <summary>运行时拒绝歧义模板并保留已有文档与冻结布局，不把两个参数合成一个。</summary>
    [Theory]
    [InlineData("json")]
    [InlineData("frx")]
    public async Task AmbiguousLoadsPreserveCurrentReport(string extension)
    {
        using Report report = await Report.FromStringAsync(Template); await report.PrepareAsync();
        var document = report.Document; var prepared = report.PreparedPages;
        string bad = extension == "json"
            ? """{"parameters":[{"name":"A","parameters":[{"name":"B"}]},{"name":"A.B"}]}"""
            : """<Report><Dictionary><Parameter Name="A"><Parameter Name="B"/></Parameter><Parameter Name="A.B"/></Dictionary></Report>""";
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => report.LoadFromStringAsync(bad, "bad." + extension));
        Assert.Same(document, report.Document); Assert.Same(prepared, report.PreparedPages);
    }

    /// <summary>深度与节点预算明确失败，不在非递归发现中截断；64层纯模型仍可发现。</summary>
    [Fact]
    public void TreeBudgetsAreExplicit()
    {
        ReportParameter root = new() { Name = "P0" }, leaf = root;
        for (int depth = 1; depth < ReportParameterTree.MaximumDepth; depth++)
        { ReportParameter child = new() { Name = "P" + depth }; leaf.Parameters.Add(child); leaf = child; }
        Assert.Equal(64, ReportParameterTree.Enumerate([root]).Count);
        leaf.Parameters.Add(new() { Name = "Beyond" });
        Assert.Throws<InvalidOperationException>(() => ReportParameterTree.Enumerate([root]));
        Assert.Throws<InvalidOperationException>(() => ReportParameterTree.Enumerate(Enumerable.Range(0, 4097).Select(i => new ReportParameter { Name = "P" + i })));
    }

    /// <summary>设计器候选显示完整路径，不会把两个金额候选混为一个叶子名。</summary>
    [Fact]
    public async Task ExpressionCatalogUsesFullParameterPaths()
    {
        using Report report = await Report.FromStringAsync(Template);
        string[] snippets = DesignerExpressionCatalog.Build(report.Document, null).Where(i => i.Category == "参数").Select(i => i.Snippet).ToArray();
        Assert.Contains("[Parameters.凭证.收费.金额]", snippets); Assert.Contains("[Parameters.凭证.科室.金额]", snippets);
        Assert.Equal(5, snippets.Length);
    }

    /// <summary>原生裸DataColumn及自定义分隔符都在字段归一化前明确为参数，不能丢掉父名称。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NativeParameterReferencesSupportDataColumnAndCustomDelimiters(bool custom)
    {
        string attribute = custom ? """Text="{Voucher.Fee}" Brackets="{,}" """ : """DataColumn="Voucher.Fee" """;
        string native = """<Report><Dictionary><Parameter Name="Voucher"><Parameter Name="Fee" Value="原默认"/></Parameter></Dictionary><ReportPage><ReportTitleBand Height="30"><TextObject Width="200" Height="20" """
            + attribute + """/></ReportTitleBand></ReportPage></Report>""";
        using Report report = await Report.FromStringAsync(native, "nested.frx");
        report.SetParameterValue("Voucher.Fee", "合成挂号费");
        Assert.Equal("合成挂号费", Text(await report.PrepareAsync()));
    }

    /// <summary>可信C#通过真实Report桥设置嵌套运行值，保留Decimal类型且不污染默认值。</summary>
    [Fact]
    public async Task TrustedScriptUsesSameNestedRuntimeBag()
    {
        using Report report = await Report.FromStringAsync(Template);
        object? value = await report.ExecuteScriptAsync("""Report.SetParameterValue("凭证.收费.金额", 21.75m); return Report.GetParameterValue("凭证.收费.金额");""");
        Assert.Equal(21.75m, value); Assert.Equal(21.75m, report.GetParameterValue("凭证.收费.金额"));
        Assert.Equal("17.00", report.GetParameter("凭证.收费.金额")!.DefaultValue);
    }

    /// <summary>脚本两种参数入口立即互见且最后一次写入有效，不只在脚本返回后合并。</summary>
    [Fact]
    public async Task ScriptBagAndReportBridgeSeeEachOthersWrites()
    {
        using Report report = await Report.FromStringAsync(Template);
        object? result = await report.ExecuteScriptAsync("""
            Parameters.Set("凭证.收费.金额", 11m);
            object first = Report.GetParameterValue("凭证.收费.金额");
            Report.SetParameterValue("凭证.收费.金额", 22m);
            return new object[] { first, Parameters.Get("凭证.收费.金额") };
            """);
        Assert.Equal(new object[] { 11m, 22m }, Assert.IsType<object[]>(result));
        Assert.Equal(22m, report.GetParameterValue("凭证.收费.金额"));
    }

    /// <summary>未被脚本改变的默认值不能被固化成运行覆盖，之后修改定义应立即可见。</summary>
    [Fact]
    public async Task ScriptDoesNotFreezeUnchangedParameterDefaults()
    {
        using Report report = await Report.FromStringAsync(Template);
        await report.ExecuteScriptAsync("return 1;");
        report.GetParameter("凭证.收费.金额")!.DefaultValue = "18.00";
        Assert.Equal(18.00m, Assert.IsType<decimal>(report.GetParameterValue("凭证.收费.金额")));
    }

    /// <summary>内部XML先检查参数层级再进入递归读器，超限不会替换旧模板。</summary>
    [Fact]
    public async Task ExcessiveXmlParameterDepthIsRejectedBeforeModelRead()
    {
        string node = "<ReportParameter><Name>Leaf</Name></ReportParameter>";
        for (int depth = 0; depth < 65; depth++) node = "<ReportParameter><Name>P</Name><Parameters>" + node + "</Parameters></ReportParameter>";
        string xml = "<ReportDocument><Parameters>" + node + "</Parameters></ReportDocument>";
        using Report report = await Report.FromStringAsync(Template); var original = report.Document;
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => report.LoadFromStringAsync(xml, "deep.xml"));
        Assert.Same(original, report.Document);
    }

    /// <summary>纯文字和表达式内字符串字面量中的参数样式文本不被迁移替换。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ParameterNormalizationProtectsDisabledTextAndCodeLiterals(bool literal)
    {
        string attribute = literal ? """Text="[&quot;[Voucher.Fee]&quot;]" """ : """Text="[Voucher.Fee]" AllowExpressions="false" """;
        string native = """<Report><Dictionary><Parameter Name="Voucher"><Parameter Name="Fee" Value="不得显示"/></Parameter></Dictionary><ReportPage><ReportTitleBand Height="30"><TextObject Width="200" Height="20" """
            + attribute + """/></ReportTitleBand></ReportPage></Report>""";
        using Report report = await Report.FromStringAsync(native, "literal.frx");
        Assert.Equal("[Voucher.Fee]", Text(await report.PrepareAsync()));
    }

    /// <summary>同名数据源命名域中裸引用拒绝并保旧，显式Parameters引用仍可正常输出。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AmbiguousSourceNamespacesRequireExplicitParameterPrefix(bool explicitPrefix)
    {
        string reference = explicitPrefix ? "[Parameters.Voucher.Fee]" : "[Voucher.Fee]";
        string native = "<Report><Dictionary><Parameter Name='Voucher'><Parameter Name='Fee' Value='参数值'/></Parameter><BusinessObjectDataSource Name='Voucher' Enabled='false'><Column Name='Fee'/></BusinessObjectDataSource></Dictionary><ReportPage><ReportTitleBand Height='30'><TextObject Width='200' Height='20' Text='"
            + reference + "'/></ReportTitleBand></ReportPage></Report>";
        using Report report = await Report.FromStringAsync(Template); var old = report.Document;
        if (!explicitPrefix)
        {
            var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => report.LoadFromStringAsync(native, "collision.frx"));
            Assert.Contains("FRX_PARAMETER_REFERENCE_AMBIGUOUS", error.Message); Assert.Same(old, report.Document);
        }
        else
        {
            await report.LoadFromStringAsync(native, "collision.frx");
            Assert.Equal("参数值", Text(await report.PrepareAsync()));
        }
    }

    private static string Text(ReportLayoutDocument document) => Assert.IsType<TextLayoutContent>(Assert.Single(Assert.Single(Assert.Single(document.Pages).Bands).Components).Content).Text;
}
