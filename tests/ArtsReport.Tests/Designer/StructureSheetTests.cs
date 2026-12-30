using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer;

/// <summary>仅测试编辑器的草稿隔离与输入防护。模板复刻由浏览器从空白进行。</summary>
public sealed class StructureSheetTests
{
    /// <summary>初始页面保留，取消没有副作用。应用后的一组修改作为一步撤销和重做。</summary>
    /// <returns>异步历史恢复操作。</returns>
    [Fact]
    public async Task SheetIsIsolatedAndHasOneUndoStep()
    {
        var state = new DesignerState();
        state.NewBlankReport();
        var sheet = state.BeginStructureEdit();
        var pages = sheet.Properties.Single(p => p.Name == "pages");
        Assert.DoesNotContain(sheet.Properties, p => p.Name is "id" or "schemaVersion");
        Assert.False(sheet.CanUnset(sheet.Properties.Single(p => p.Name == "name")));
        Assert.False(sheet.CanUnset(pages));
        sheet.Add(pages);
        sheet.Back(0);
        sheet.Add(pages);
        Assert.Single(state.Report.Pages);
        await state.ApplyStructureEditAsync(sheet);
        Assert.Equal(3, state.Report.Pages.Count);
        await state.UndoAsync();
        Assert.Single(state.Report.Pages);
        await state.RedoAsync();
        Assert.Equal(3, state.Report.Pages.Count);
    }

    /// <summary>过期窗口不能覆盖已编辑文档。</summary>
    /// <returns>异步应用草稿操作。</returns>
    [Fact]
    public async Task StaleDraftCannotOverwriteNewerWork()
    {
        var state = new DesignerState();
        state.NewBlankReport();
        var stale = state.BeginStructureEdit();
        var current = state.BeginStructureEdit();
        current.Add(current.Properties.Single(p => p.Name == "pages"));
        await state.ApplyStructureEditAsync(current);
        await Assert.ThrowsAsync<InvalidOperationException>(() => state.ApplyStructureEditAsync(stale));
        Assert.Equal(2, state.Report.Pages.Count);
    }

    /// <summary>标量输入框不接受整份文档、数组、越界枚举或无穷值。</summary>
    [Fact]
    public void RejectsStructuredInputAndInvalidScalars()
    {
        Assert.Throws<FormatException>(() => StructureSheet.ReadValue("{}", typeof(ReportDocument)));
        Assert.Throws<FormatException>(() => StructureSheet.ReadValue("[]", typeof(List<ReportPage>)));
        Assert.Throws<FormatException>(() => StructureSheet.ReadValue("123456", typeof(ReportBandKind)));
        Assert.Throws<FormatException>(() => StructureSheet.ReadValue("NaN", typeof(double)));
        Assert.Equal("{}", StructureSheet.ReadValue("{}", typeof(string)));
        Assert.Equal(12.5, StructureSheet.ReadValue("12.5", typeof(double)));
    }
}
