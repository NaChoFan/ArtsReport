using System.Text.Json;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Integration;

/// <summary>附加程序集的真实Roslyn编译和三格式声明回归；不执行外部业务代码或操作设备。</summary>
public sealed class ReportAssemblyTests
{
    private const string Template = "{\"pages\":[{\"bands\":[]}]}";
    private const string JsonScript = "using (var json = System.Text.Json.JsonDocument.Parse(\"{\\\"price\\\":12.3456}\")) { return json.RootElement.GetProperty(\"price\").GetDecimal(); }";
    private const string BusinessScript = "ArtsReport.Tests.Integration.HostScriptFunctions.Total(3m, 12.3456m)";

    /// <summary>单个和列表重载保留声明顺序/重复，数组输入输出隔离，坏批次不部分添加。</summary>
    [Fact]
    public async Task RegistrationIsAtomicAndDefensive()
    {
        using Report report = await Report.FromStringAsync(Template, "references.json");
        string[] initial = ["System.Text.Json.dll"]; report.ReferencedAssemblies = initial;
        initial[0] = "changed.dll";
        report.AddReferencedAssembly("System.Runtime.dll");
        report.AddReferencedAssembly(new List<string> { "System.Text.Json.dll", "missing.dll" });
        string[] expected = ["System.Text.Json.dll", "System.Runtime.dll", "System.Text.Json.dll", "missing.dll"];
        Assert.Equal(expected, report.ReferencedAssemblies);
        string[] copy = report.ReferencedAssemblies; copy[0] = "changed.dll"; Assert.Equal(expected, report.ReferencedAssemblies);
        Assert.Throws<ArgumentException>(() => report.AddReferencedAssembly(new[] { "valid.dll", " " }));
        Assert.Throws<ArgumentException>(() => report.AddReferencedAssembly("injected\nassembly.dll"));
        Assert.Throws<ArgumentNullException>(() => report.AddReferencedAssembly((IList<string>)null!));
        Assert.Throws<ArgumentNullException>(() => report.ReferencedAssemblies = null!);
        Assert.Throws<ArgumentException>(() => report.ReferencedAssemblies = ["valid.dll", ""]);
        Assert.Equal(expected, report.ReferencedAssemblies);
    }

    /// <summary>绝对路径、短名称、DLL短名和完整程序集名称均进入现有Roslyn编译，返回真实Decimal。</summary>
    [Theory]
    [InlineData("path")]
    [InlineData("simple")]
    [InlineData("dll")]
    [InlineData("full")]
    public async Task DeclaredReferencesActuallyCompile(string kind)
    {
        using Report report = await Report.FromStringAsync(Template, "references.json");
        await Assert.ThrowsAsync<ReportScriptException>(() => report.ExecuteScriptAsync(BusinessScript));
        var assembly = typeof(HostScriptFunctions).Assembly;
        string reference = kind switch
        {
            "path" => assembly.Location,
            "simple" => assembly.GetName().Name!,
            "full" => assembly.FullName!,
            _ => assembly.GetName().Name! + ".dll",
        };
        report.AddReferencedAssembly([reference, "System.Runtime.dll"]);
        Assert.Equal(37.0368m, Assert.IsType<decimal>(await report.ExecuteScriptAsync(BusinessScript)));
    }

    /// <summary>原Assembly入口仍与新增名称入口汇合，不产生第二条脚本执行管线。</summary>
    [Fact]
    public async Task ExistingAssemblyRegistrationStillWorks()
    {
        using Report report = await Report.FromStringAsync(Template, "references.json");
        await Assert.ThrowsAsync<ReportScriptException>(() => report.ExecuteScriptAsync(BusinessScript));
        report.RegisterAssembly(typeof(HostScriptFunctions).Assembly); report.AddReferencedAssembly("System.Runtime.dll");
        Assert.Equal(37.0368m, Assert.IsType<decimal>(await report.ExecuteScriptAsync(BusinessScript)));
    }

    /// <summary>三格式保存原始声明（含完整名称逗号），重开后可编译；加载/准备不自动解析不存在的程序集。</summary>
    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("frx")]
    public async Task ReferenceMetadataRoundTripsWithoutAutomaticExecution(string extension)
    {
        using Report report = await Report.FromStringAsync(Template, "references.json");
        string[] names = [typeof(JsonDocument).Assembly.FullName!, "System.Runtime.dll"];
        report.ReferencedAssemblies = names;
        string content = await report.SaveContentAsync("references." + extension);
        using Report reopened = await Report.FromStringAsync(content, "references." + extension);
        Assert.Equal(names, reopened.ReferencedAssemblies);
        Assert.Equal(12.3456m, Assert.IsType<decimal>(await reopened.ExecuteScriptAsync(JsonScript)));
        reopened.AddReferencedAssembly("ArtsReport.DoesNotExist.52395.dll");
        reopened.Document.ScriptCode = "throw new System.Exception(\"不得自动执行\");";
        await reopened.PrepareAsync(); Assert.True(reopened.IsPrepared);
        ReportScriptException failure = await Assert.ThrowsAsync<ReportScriptException>(() => reopened.ExecuteScriptAsync("1 + 2"));
        Assert.NotNull(failure.InnerException); Assert.DoesNotContain("52395", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>官方FRX的CRLF编码原样表达数组语义，不能按逗号拆散程序集强名称。</summary>
    [Fact]
    public async Task NativeFrxNewlineArrayIsPreserved()
    {
        const string frx = "<Report ReferencedAssemblies=\"Business, Version=1.2.3.4, Culture=neutral&#13;&#10;Other.dll&#13;&#10;Other.dll\"><ReportPage Name=\"Page1\"/></Report>";
        using Report report = await Report.FromStringAsync(frx, "references.frx");
        string[] names = ["Business, Version=1.2.3.4, Culture=neutral", "Other.dll", "Other.dll"];
        Assert.Equal(names, report.ReferencedAssemblies);
        XDocument saved = XDocument.Parse((await report.SaveContentAsync("references.frx")).TrimStart('\uFEFF'));
        Assert.Equal(string.Join("\r\n", names), saved.Root!.Attribute("ReferencedAssemblies")!.Value);
    }

    /// <summary>取消先于缺失引用解析；清理清除每实例模板声明与显式Assembly编译引用（不卸载进程程序集）。</summary>
    [Fact]
    public async Task CancellationClearAndDisposalRespectLifetime()
    {
        Report report = await Report.FromStringAsync(Template, "references.json");
        try
        {
            report.AddReferencedAssembly("ArtsReport.DoesNotExist.52395.dll");
            using CancellationTokenSource source = new(); source.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.ExecuteScriptAsync("1 + 2", source.Token));
            report.ReferencedAssemblies = ["System.Runtime.dll"];
            report.RegisterAssembly(typeof(HostScriptFunctions).Assembly);
            Assert.Equal(37.0368m, Assert.IsType<decimal>(await report.ExecuteScriptAsync(BusinessScript)));
            report.Clear(); Assert.Empty(report.ReferencedAssemblies);
            await Assert.ThrowsAsync<ReportScriptException>(() => report.ExecuteScriptAsync(BusinessScript));
        }
        finally { report.Dispose(); }
        Assert.Throws<ObjectDisposedException>(() => report.AddReferencedAssembly("System.Runtime.dll"));
        Assert.Throws<ObjectDisposedException>(() => report.ReferencedAssemblies = []);
    }

    /// <summary>子报表页视图共享父报表声明，与参数/数据/脚本共享规则一致。</summary>
    [Fact]
    public void SubreportPageViewSharesDeclarations()
    {
        ReportDocument document = new() { Pages = [new() { Name = "Child" }], ReferencedAssemblies = ["Business.dll"] };
        var child = document.ResolveSubreport(new SubreportObject { ReportPageName = "Child" });
        Assert.NotNull(child); Assert.Same(document.ReferencedAssemblies, child.ReferencedAssemblies);
    }

    /// <summary>同一设计器编辑/撤销/重做后保存仍保留引用声明，不能只验证宿主自读自写。</summary>
    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("frx")]
    public async Task DesignerEditHistoryPreservesReferences(string extension)
    {
        using Report report = await Report.FromStringAsync(Template, "references.json");
        string[] names = ["Business, Version=1.2.3.4, Culture=neutral", "System.Runtime.dll"];
        report.ReferencedAssemblies = names;
        string fileName = "designer." + extension;
        var state = new ArtsReport.Designer.WebAssembly.State.DesignerState();
        await state.OpenTemplateAsync(await report.SaveContentAsync(fileName), fileName);
        // 空白模板没有选中Band；直接AddText不会发生编辑，随后Undo会撤销“打开模板”本身。
        Assert.Null(state.ErrorMessage); state.UpdateReportScriptCode("// 仅编辑声明，不执行代码");
        await state.UndoAsync(); Assert.Equal(names, state.Report.ReferencedAssemblies);
        await state.RedoAsync(); Assert.Equal(names, state.Report.ReferencedAssemblies);
        using Report saved = await Report.FromStringAsync(await state.SaveTemplateAsync(fileName), fileName);
        Assert.Equal(names, saved.ReferencedAssemblies);
    }
}
