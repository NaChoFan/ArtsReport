using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Designer.Abstractions;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Scripting;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Text;

/// <summary>文本原生条件读写、对象隐藏、按序覆盖和错误边界验证。</summary>
public sealed class TextHighlightCompatibilityTests
{
    /// <summary>普通文本与分格文本复用条件链，三格式后真实数据保持按序样式及对象隐藏。</summary>
    [Theory]
    [InlineData(TemplateFormat.Json, false)] [InlineData(TemplateFormat.Xml, false)] [InlineData(TemplateFormat.Frx, false)]
    [InlineData(TemplateFormat.Json, true)] [InlineData(TemplateFormat.Xml, true)] [InlineData(TemplateFormat.Frx, true)]
    public async Task NativeTextConditionsRoundTripAndApplyInOrder(TemplateFormat format, bool cellular)
    {
        var source = Source(); if (cellular) source.Descendants("TextObject").Single().Name = "CellularTextObject";
        using var input = Stream(source); var options = new ReportLoadOptions { RejectUnsupportedContent = true };
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, options); Assert.Empty(options.Diagnostics);
        IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        var text = Assert.IsAssignableFrom<TextObject>(report.Pages[0].Bands[0].Components[0]); Assert.Equal(cellular, text is CellularTextObject);
        Assert.Equal(3, text.ConditionalFormats.Count); Assert.False(text.ConditionalFormats[2].Visible);
        var context = new ReportExecutionContext(); context.SetTable(new("Rows", new[] { 1, 3, 0 }.Select(value => new ReportDataRow(new Dictionary<string, object?> { ["Amount"] = value }))));
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, runtime) => evaluator.Evaluate(expression, new() { ExecutionContext = runtime }) });
        var components = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).ToArray(); Assert.Equal(3, components.Length);
        Assert.True(components[0].IsVisible); Assert.Equal("Segoe UI", components[0].FontFamily); Assert.True(components[0].Bold);
        var styled = components[1]; Assert.True(styled.IsVisible); Assert.Equal("#445566", styled.Background); Assert.Equal("#ff0000", styled.Foreground);
        Assert.Equal("Calibri", styled.FontFamily); Assert.Equal(14, styled.FontSize); Assert.False(styled.Bold); Assert.True(styled.Italic);
        Assert.Equal(ReportBorderLines.All, styled.BorderLines); Assert.Equal("#0000ff", styled.BorderColor); Assert.Equal(2, styled.BorderWidth);
        Assert.False(components[2].IsVisible); Assert.True(text.IsVisible); Assert.Equal("#ffffff", text.Background);
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout })).Content);
        Assert.Contains("#445566", html); Assert.Contains("Calibri", html);
    }

    /// <summary>文本允许对象隐藏，但未知/非法样式仍诊断，严格模式拒绝并保留原节点位置。</summary>
    [Theory]
    [InlineData("unknown")] [InlineData("nested")] [InlineData("Underline")] [InlineData("duplicate")]
    [InlineData("badbool")] [InlineData("color")] [InlineData("size")]
    public async Task UnsupportedTextHighlightIsDiagnosed(string feature)
    {
        var source = Source(); var highlight = source.Descendants("Highlight").Single(); var condition = highlight.Elements("Condition").First();
        switch (feature)
        {
            case "unknown": condition.SetAttributeValue("UnknownBehavior", true); break;
            case "nested": condition.Add(new XElement("Font")); break;
            case "Underline": condition.SetAttributeValue("Font", "Arial, 10pt, style=Underline"); break;
            case "duplicate": highlight.Parent!.Add(new XElement(highlight)); break;
            case "badbool": condition.SetAttributeValue("ApplyFill", "bad"); break;
            case "color": condition.SetAttributeValue("TextFill", "UnknownColor"); break;
            case "size": condition.SetAttributeValue("Font", "Arial, -1pt"); break;
        }
        using var input = Stream(source); var serializer = new FrxReportTemplateSerializer(); ReportLoadOptions options = new();
        await serializer.ReadAsync(input, options); var diagnostic = Assert.Single(options.Diagnostics);
        Assert.Equal("FRX_TEXT_HIGHLIGHT_UNSUPPORTED", diagnostic.Code); Assert.Contains("TextObject[AmountText]/Highlight", diagnostic.Path); Assert.True(diagnostic.Line > 0);
        input.Position = 0; await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => serializer.ReadAsync(input, new() { RejectUnsupportedContent = true }));
    }

    /// <summary>条件不是布尔值必须失败，而不是像无匹配一样悄悄跳过。</summary>
    [Theory]
    [InlineData("string")] [InlineData("number")] [InlineData("null")] [InlineData("missing")]
    public void ComponentConditionRejectsNonBooleanAndMissingEvaluator(string feature)
    {
        var text = new TextObject { Text = "plain", ConditionalFormats = [new() { Condition = "test", Background = "#123456" }] };
        ReportLayoutOptions options = new();
        if (feature != "missing") options.EvaluateExpression = (_, _) => feature switch { "string" => "true", "number" => 1, _ => null };
        Assert.Throws<ReportLayoutException>(() => new ReportComponentLayoutFactory().Create(text, 0, options));
        Assert.Null(text.Background);
    }

    /// <summary>取消后不能接受刚返回的true，保留原令牌并恢复布局内部作用域。</summary>
    [Fact]
    public async Task ComponentConditionCancellationDoesNotCommitReturnedMatch()
    {
        using CancellationTokenSource cancellation = new();
        var text = new TextObject { Name = "CancelText", Text = "plain", Width = 30, Height = 5, ConditionalFormats = [new() { Condition = "cancel", Background = "#123456" }] };
        var report = new ReportDocument { Pages = [new() { Bands = [new() { Height = 10, Components = [text] }] }] };
        ReportLayoutOptions options = new() { EvaluateExpression = (_, _) => { cancellation.Cancel(); return true; } };
        var original = options.EvaluateExpression;
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ReportLayoutEngine().LayoutAsync(report, options, cancellation.Token));
        Assert.Equal(cancellation.Token, error.CancellationToken); Assert.Same(original, options.EvaluateExpression); Assert.Null(text.Background);
    }

    /// <summary>组件条件样式静态校验允许对象隐藏，非法参数定位规则而不求值。</summary>
    [Fact]
    public void ComponentStaticValidationAllowsHiddenAndLocatesInvalidStyle()
    {
        TextObject text = new() { Name = "InvalidText", Width = 30, Height = 5, ConditionalFormats = [new() { Condition = "never-evaluate", FontSize = double.NaN }, new() { Condition = "true", Visible = false }] };
        var report = new ReportDocument { Pages = [new() { Bands = [new() { Height = 10, Components = [text] }] }] };
        var issues = new ReportTemplateValidator().Validate(report).Where(issue => issue.Code == "COMPONENT_HIGHLIGHT_INVALID").ToArray();
        var issue = Assert.Single(issues); Assert.Equal(text.Id, issue.ObjectId); Assert.EndsWith("InvalidText/条件[0]", issue.Path);
        Assert.Null(text.ConditionalFormats[1].GetValidationError());
    }

    /// <summary>读取固定仓库回归样本。</summary>
    private static XDocument Source() => XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-text-highlight.frx"));
    /// <summary>生成供生产读写器保存行列信息的输入。</summary>
    private static MemoryStream Stream(XDocument source) => new(Encoding.UTF8.GetBytes(source.ToString()));
}
