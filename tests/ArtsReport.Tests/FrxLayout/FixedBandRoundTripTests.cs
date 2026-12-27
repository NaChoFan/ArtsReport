using ArtsReport.Core;
using ArtsReport.Integration;

namespace ArtsReport.Tests.FrxLayout;

/// <summary>验证页眉、页脚的子带链和单列布局偏好在设计器常用的 FRX 另存后仍然可编辑。</summary>
public sealed class FixedBandRoundTripTests
{
    /// <summary>新建报表的示例数据不需要外部注册。路径不能借内联扩展变成文件源。</summary>
    [Fact]
    public async Task NewReportRetainsSampleDataAfterSavingAsFrx()
    {
        var designer = new ArtsReport.Designer.WebAssembly.State.DesignerState();
        designer.NewReport();
        var serializer = new ArtsReport.Compatibility.FastReport.FrxReportTemplateSerializer();
        using var stream = new MemoryStream();
        await serializer.WriteAsync(designer.Report, stream, new());
        stream.Position = 0;
        var saved = await serializer.ReadAsync(stream, new());
        var sample = Assert.Single(saved.DataSources);
        Assert.Equal(ReportDataSourceKind.Json, sample.Kind);
        Assert.Equal(Assert.Single(designer.Report.DataSources).Source, sample.Source);
        using var report = new Report();
        await report.LoadFromStringAsync("""
            <Report><Dictionary><BusinessObjectDataSource Name="Data" ArtsReport.InlineJson="data.json"/></Dictionary>
              <ReportPage Name="Page1"/>
            </Report>
            """, "other.frx");
        Assert.Equal(ReportDataSourceKind.Object, Assert.Single(report.Document.DataSources).Kind);
    }

    /// <summary>再次导入后，父子关系、子带文本和内联子页指向必须与保存前相同。</summary>
    [Fact]
    public async Task PreserveChildChainsAndPageReferences()
    {
        using var source = new Report();
        await source.LoadFromStringAsync("""
            <Report>
              <ReportPage Name="Main">
                <PageHeaderBand Name="Head" Height="19">
                  <ChildBand Name="Level1" Height="10"><ChildBand Name="Level2" Height="11"><TextObject Name="Top" Text="上"/></ChildBand></ChildBand>
                </PageHeaderBand>
                <DataBand Name="Rows" Height="30" Columns.Layout="DownThenAcross">
                  <SubreportObject Name="Detail" Width="120" Height="20" ReportPage="Other"/>
                </DataBand>
                <PageFooterBand Name="Foot" Height="20">
                  <ChildBand Name="Bottom" Height="15"><TextObject Name="End" Text="下"/></ChildBand>
                </PageFooterBand>
              </ReportPage>
              <ReportPage Name="Other"><DataBand Name="Nested" Height="12"/></ReportPage>
            </Report>
            """, "source.frx");
        var serializer = new ArtsReport.Compatibility.FastReport.FrxReportTemplateSerializer();
        using var stream = new MemoryStream();
        await serializer.WriteAsync(source.Document, stream, new());
        stream.Position = 0;
        var saved = await serializer.ReadAsync(stream, new());
        var bands = saved.Pages[0].Bands;
        Assert.Equal(["Head", "Level1", "Level2", "Rows", "Foot", "Bottom"], bands.Select(b => b.Name));
        Assert.Equal(["Head", "Level1", "Foot"], bands.Where(b => b.Kind == ReportBandKind.Child).Select(b => b.ParentBandName));
        Assert.Equal(["上", "下"], bands.SelectMany(b => b.Components).OfType<TextObject>().Select(t => t.Text));
        Assert.Equal(DataBandColumnLayout.DownThenAcross, bands[3].ColumnLayout);
        var detail = Assert.IsType<SubreportObject>(Assert.Single(bands[3].Components));
        Assert.Equal("Other", detail.ReportPageName);
        Assert.Equal("Other", detail.TemplateReference);
    }
}
