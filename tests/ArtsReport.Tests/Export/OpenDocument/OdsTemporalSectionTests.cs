using System.Globalization;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Excel.OpenDocument;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.OpenDocument;

/// <summary>时间多段必须按原数值选择编码，文字/零段不能错误强制日期，跨根映射必须保留完整上下文。</summary>
public sealed class OdsTemporalSectionTests
{
    private static readonly XNamespace Office="urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Number="urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
    private static readonly XNamespace Style="urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Table="urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Text="urn:oasis:names:tc:opendocument:xmlns:text:1.0";

    /// <summary>同类及混合类型都保留原始符号，写出类型只由实际命中的数值段决定。</summary>
    /// <param name="code">完整多段代码。</param>
    /// <param name="value">原始Excel数值。</param>
    /// <param name="type">输出原生类型。</param>
    /// <param name="native">输出值属性，文字/无值时为空。</param>
    [Theory]
    [InlineData("[h]:mm;([h]:mm);\"zero\";\"ID:\"@", -1.25,"time","-P1DT6H")]
    [InlineData("[h]:mm;([h]:mm);\"zero\";\"ID:\"@", 1.25,"time","P1DT6H")]
    [InlineData("[h]:mm;([h]:mm);\"zero\";\"ID:\"@", 0,"float","0")]
    [InlineData("[>1][h]:mm;mm:ss", 2,"time","P2D")]
    [InlineData("[>1][h]:mm;mm:ss", -0.5,"time","-PT12H")]
    [InlineData("[>1][h]:mm", 0.5,"float","0.5")]
    [InlineData("[>1][h]:mm", 2,"time","P2D")]
    [InlineData("yyyy-mm-dd;\"negative\";\"zero\";\"ID:\"@", 1,"date","1900-01-01T00:00:00")]
    [InlineData("yyyy-mm-dd;\"negative\";\"zero\";\"ID:\"@", 59,"date","1900-02-28T00:00:00")]
    [InlineData("yyyy-mm-dd;\"negative\";\"zero\";\"ID:\"@", 61,"date","1900-03-01T00:00:00")]
    [InlineData("yyyy-mm-dd;\"negative\";\"zero\";\"ID:\"@", 0,"float","0")]
    [InlineData("yyyy-mm-dd;\"negative\";\"zero\";\"ID:\"@", -1,"float","-1")]
    [InlineData("yyyy-mm-dd;[h]:mm", -0.25,"time","-PT6H")]
    [InlineData("yyyy-mm-dd;[h]:mm", 45000,"date","2023-03-15T00:00:00")]
    [InlineData("[>100]yyyy-mm-dd;0.00", 45000,"date","2023-03-15T00:00:00")]
    [InlineData("[>100]yyyy-mm-dd;0.00", 2,"float","2")]
    [InlineData("[Red]yyyy-mm-dd", 1,"date","1900-01-01T00:00:00")]
    [InlineData("[=0][h]:mm;0.00",0,"time","PT0S")]
    [InlineData("[<=1][h]:mm;0.00",0.5,"time","PT12H")]
    [InlineData("[>=1][h]:mm;0.00",2,"time","P2D")]
    [InlineData("[<1][h]:mm;0.00",2,"float","2")]
    [InlineData("[<>0][h]:mm;0.00",-0.25,"time","-PT6H")]
    [InlineData("[>1][h]:mm;0.00",-0.25,"float","-0.25")]
    [InlineData("[>0]yyyy-mm-dd;0.00",0,"float","0")]
    [InlineData("[>0]yyyy-mm-dd;0.00",1,"date","1900-01-01T00:00:00")]
    public async Task SelectedSectionControlsOutputType(string code,double value,string type,string native)
    {
        TextLayoutContent original=new() { Text="准备原文",NumericValue=value }; XDocument package=await ExportAsync(code,original); XElement cell=Cell(package);
        Assert.Equal(type,cell.Attribute(Office+"value-type")?.Value);
        Assert.Equal(native,cell.Attribute(Office+(type=="date"?"date-value":type=="time"?"time-value":"value"))?.Value);
        Assert.Equal("准备原文",cell.Element(Text+"p")?.Value); Assert.Equal(value,original.NumericValue); Assert.Null(original.DateTimeValue); Assert.Null(original.TimeSpanValue); Assert.Null(cell.Attribute(Table+"formula")); ValidateMaps(package);
    }

    /// <summary>新条件日历早期区间、虚构日与范围溢出不能落到另一日，数值回退文字也不能误走第四文字前缀。</summary>
    /// <param name="code">含时间语义和文字分支的代码。</param>
    /// <param name="value">不能按本多段契约无损编码的值。</param>
    [Theory]
    [InlineData("[<61]yyyy-mm-dd;0.00;\"zero\";\"ID:\"@",59)]
    [InlineData("yyyy-mm-dd;\"negative\";\"zero\";\"ID:\"@",60)]
    [InlineData("yyyy-mm-dd;\"negative\";\"zero\";\"ID:\"@",0.5)]
    [InlineData("dddd;yyyy-mm-dd;\"zero\";\"ID:\"@",59)]
    [InlineData("[h]:mm;([h]:mm);\"zero\";\"ID:\"@",double.MaxValue)]
    public async Task NumericTemporalFallbackDoesNotBecomeTextInput(string code,double value)
    {
        XDocument package=await ExportAsync(code,new() { Text="准备原文",NumericValue=value }); XElement cell=Cell(package),style=Named(package,cell.Attribute(Table+"style-name")!.Value);
        Assert.Equal("string",cell.Attribute(Office+"value-type")?.Value); Assert.Equal("准备原文",cell.Element(Text+"p")?.Value);
        Assert.Null(style.Attribute(Style+"data-style-name")); Assert.Empty(style.Elements(Style+"map"));
    }

    /// <summary>真实字符串/PreserveText仍使用文字分支，不能因为日历/时间段把0012变成日期或数值。</summary>
    /// <param name="code">时间/日历多段加文字分支。</param>
    [Theory]
    [InlineData("yyyy-mm-dd;\"negative\";\"zero\";\"ID:\"@")]
    [InlineData("[h]:mm;([h]:mm);\"zero\";\"ID:\"General")]
    [InlineData("yyyy-mm-dd;\"ID:\"@")]
    public async Task TrueTextKeepsItsTypeBranch(string code)
    {
        XDocument package=await ExportAsync(code,new() { Text="0012",NumericValue=12,PreserveText=true }); XElement cell=Cell(package),source=Named(package,cell.Attribute(Table+"style-name")!.Value);
        Assert.Equal("string",cell.Attribute(Office+"value-type")?.Value); Assert.Equal("0012",cell.Element(Text+"p")?.Value);
        Assert.Equal("of:is-true-formula(ISTEXT([.A1]))",source.Elements(Style+"map").First().Attribute(Style+"condition")?.Value); ValidateMaps(package);
    }

    /// <summary>每段保留各自字段、颜色、区域；普通条件数字分支不得继承时间根专用属性。</summary>
    [Fact]
    public async Task TemporalHeadersAndGeneralFallbackRemainNative()
    {
        XDocument package=await ExportAsync("[Red][$-409][>1][h]:mm;[Blue][$-407]hh:mm",new() { Text="原",NumericValue=2 });
        Assert.Contains(package.Descendants(Number+"time-style"),data=>OdsPackageTestReader.CultureName(data)=="en-US"&&data.Attribute(Number+"truncate-on-overflow")?.Value=="false");
        Assert.Contains(package.Descendants(Number+"time-style"),data=>OdsPackageTestReader.CultureName(data)=="de-DE"&&data.Attribute(Number+"truncate-on-overflow")?.Value=="true");
        XDocument fallback=await ExportAsync("[$-409][>1][h]:mm",new() { Text="原",NumericValue=0.5 });
        Assert.DoesNotContain(fallback.Descendants(Number+"number-style"),data=>data.Attribute(Number+"truncate-on-overflow") is not null||data.Attribute(Number+"format-source") is not null); ValidateMaps(package); ValidateMaps(fallback);
    }

    /// <summary>已有真实日历值不往返浮点、不改变本地钟表字段。</summary>
    [Fact]
    public async Task TypedCalendarRemainsCalendar()
    {
        DateTime date=new(2026,12,1,13,14,15,DateTimeKind.Local); var value=new TextLayoutContent { Text="原日期",DateTimeValue=date };
        XDocument package=await ExportAsync("yyyy-mm-dd;[h]:mm;\"zero\";@",value);
        Assert.Equal("2026-12-01T13:14:15",Cell(package).Attribute(Office+"date-value")?.Value); Assert.Equal(date,value.DateTimeValue); Assert.Null(value.NumericValue);
    }

    /// <summary>已有原生时长保留精确ticks，不因多段而先转天数浮点。</summary>
    [Fact]
    public async Task TypedDurationRemainsExactDuration()
    {
        TimeSpan duration=TimeSpan.FromTicks(-123456789); var value=new TextLayoutContent { Text="原时长",TimeSpanValue=duration };
        XDocument package=await ExportAsync("[h]:mm;([h]:mm);\"zero\";@",value);
        Assert.Equal(System.Xml.XmlConvert.ToString(duration),Cell(package).Attribute(Office+"time-value")?.Value); Assert.Equal(duration,value.TimeSpanValue); Assert.Null(value.NumericValue);
    }

    /// <summary>ODF日期/时间数据根必需至少一个对应字段，条件投影不能用纯文字空段伪装合法日期。</summary>
    /// <param name="code">包含文字或其他数据根的时间格式。</param>
    [Theory]
    [InlineData("yyyy-mm-dd;\"negative\";\"zero\";@")]
    [InlineData("[h]:mm;([h]:mm);\"zero\";@")]
    [InlineData("yyyy-mm-dd;[h]:mm")]
    public async Task EveryTemporalDefinitionContainsRequiredFields(string code)
    {
        XDocument package=await ExportAsync(code,new() { Text="原",NumericValue=45000 });
        foreach (XElement date in package.Descendants(Number+"date-style"))
            Assert.Contains(date.Elements(),element=>element.Name.Namespace==Number&&new[] { "year","month","day","day-of-week","hours","minutes","seconds","am-pm" }.Contains(element.Name.LocalName));
        foreach (XElement time in package.Descendants(Number+"time-style"))
            Assert.Contains(time.Elements(),element=>element.Name.Namespace==Number&&new[] { "hours","minutes","seconds","am-pm" }.Contains(element.Name.LocalName));
    }

    /// <summary>表格格复用同一编码及回退规则，不由组件级默认码覆盖实际格格式。</summary>
    /// <param name="code">格级格式。</param>
    /// <param name="value">格原值。</param>
    /// <param name="type">期望原生类型。</param>
    [Theory]
    [InlineData("[h]:mm;([h]:mm);\"zero\";@",-0.25,"time")]
    [InlineData("yyyy-mm-dd;\"negative\";\"zero\";\"ID:\"@",60,"string")]
    public async Task TableCellUsesTheSameTemporalPlan(string code,double value,string type)
    {
        ReportLayoutDocument layout=Layout("0.00",new() { Text="不用" });
        layout.Pages[0].Bands[0].Components[0].Content=new TableLayoutContent { ColumnWidths=[100],Rows=[new() { Height=8,Cells=[new() { Text="原表格",NumericValue=value,FormatString=code }] }] };
        XDocument package=OdsPackageTestReader.Read((await new OdsReportExporter().RenderAsync(new() { LayoutDocument=layout })).Content);
        Assert.Equal(type,Cell(package).Attribute(Office+"value-type")?.Value); Assert.Equal("原表格",Cell(package).Element(Text+"p")?.Value);
    }

    /// <summary>未知后段、非法时间字段组合和条件必须先完整校验，不能只接受可识别日期首段。</summary>
    /// <param name="code">非法代码。</param>
    [Theory]
    [InlineData("yyyy-mm-dd;[Unknown]hh:mm")] [InlineData("yyyy-mm-dd;[hhh]:mm")]
    [InlineData("[h]:[m]")] [InlineData("hh:mm;mm:ss;[>0]yyyy")]
    [InlineData("yyyy-mm-dd;hh:mm;0.00;[>0]@")] [InlineData("yyyy-mm-dd;\"broken")]
    public async Task InvalidTemporalTailCannotPartiallyPass(string code)=>await Assert.ThrowsAsync<ReportRenderingException>(()=>ExportAsync(code,new() { Text="保留",NumericValue=45000 }));

    /// <summary>实际FPX/Report流入口保留时间多段及准备快照。</summary>
    [Fact]
    public async Task FormalPreparedExportSupportsTemporalSections()
    {
        using MemoryStream prepared=new(); await new FpxPreparedLayoutWriter().WriteAsync(prepared,Layout("yyyy-mm-dd;[h]:mm",new() { Text="原",NumericValue=-0.25 }),"时间多段"); prepared.Position=0;
        using Report report=new(); await report.LoadPreparedAsync(prepared); var snapshot=report.PreparedPages; using MemoryStream output=new(); await report.ExportAsync(RenderFormat.Ods,output);
        Assert.Equal("-PT6H",Cell(OdsPackageTestReader.Read(output.ToArray())).Attribute(Office+"time-value")?.Value); Assert.Same(snapshot,report.PreparedPages);
    }

    /// <summary>所有数据映射目标同根，格目标同族且无递归；都必须为公共定义。</summary>
    private static void ValidateMaps(XDocument package)
    {
        foreach (XElement map in package.Descendants(Style+"map")) { XElement target=Named(package,map.Attribute(Style+"apply-style-name")!.Value); Assert.Equal(map.Parent!.Name,target.Name); Assert.Equal(Office+"styles",target.Parent!.Name);
            if (target.Name==Style+"style") { Assert.Equal("table-cell",target.Attribute(Style+"family")?.Value); Assert.Empty(target.Elements(Style+"map")); } }
    }
    /// <summary>解析真实名称。</summary>
    private static XElement Named(XDocument package,string name)=>package.Descendants().Single(element=>element.Attribute(Style+"name")?.Value==name);
    /// <summary>取得实际业务格。</summary>
    private static XElement Cell(XDocument package)=>package.Descendants(Table+"table-cell").Single(element=>element.Attribute(Office+"value-type") is not null);
    /// <summary>构造单格布局。</summary>
    private static ReportLayoutDocument Layout(string code,TextLayoutContent value)=>new() { Pages=[new() { Width=140,Height=100,Bands=[new() { Components=[new() { ComponentKind=nameof(TextObject),Bounds=new(0,0,100,8),FormatString=code,Content=value }] }] }] };
    /// <summary>实际原生包出口。</summary>
    private static async Task<XDocument> ExportAsync(string code,TextLayoutContent value)=>OdsPackageTestReader.Read((await new OdsReportExporter().RenderAsync(new() { LayoutDocument=Layout(code,value) })).Content);
}
