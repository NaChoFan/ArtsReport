using System.Reflection;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using Microsoft.AspNetCore.Components;

namespace ArtsReport.Tests.Designer;

/// <summary>验证默认值启用开关、模型事务和模板往返保留null与空文本差别。</summary>
public sealed class ParameterDefaultValueInputTests
{
    /// <summary>界面启用/关闭后的状态必须在三种模板中保留，并能撤销到原始默认值。</summary>
    [Theory]
    [InlineData("report.artsreport.json", true)]
    [InlineData("report.artsreport.xml", true)]
    [InlineData("report.frx", true)]
    [InlineData("report.artsreport.json", false)]
    [InlineData("report.artsreport.xml", false)]
    [InlineData("report.frx", false)]
    public async Task DefaultValueToggleRoundTripsTemplateAndUndo(string fileName, bool enabled)
    {
        DesignerState state = new();
        ReportDataSource source = new() { Name = "DefaultValueSource", Kind = ReportDataSourceKind.Sql, Query = "select 1" };
        ReportDataParameter parameter = new() { Name = "Code", DefaultValue = enabled ? null : "原默认值" };
        source.Parameters.Add(parameter);
        state.Report.DataSources.Add(source);
        var input = Create(parameter.DefaultValue, value => state.UpdateDataParameter(parameter, item => item.DefaultValue = value));
        await Call(input, "ToggleAsync", enabled);
        string? expected = enabled ? string.Empty : null;
        Assert.Equal(expected, parameter.DefaultValue);
        string saved = await state.SaveTemplateAsync(fileName);
        Assert.Null(state.ErrorMessage);
        DesignerState loaded = new();
        await loaded.OpenTemplateAsync(saved, fileName);
        Assert.Null(loaded.ErrorMessage);
        Assert.Equal(expected, Assert.Single(loaded.Report.DataSources.Single(item => item.Name == source.Name).Parameters).DefaultValue);
        await state.UndoAsync();
        Assert.Equal(enabled ? null : "原默认值", Assert.Single(state.Report.DataSources.Single(item => item.Name == source.Name).Parameters).DefaultValue);
    }

    /// <summary>默认文本不裁剪空白，禁用时延迟到达的文本事件不能重新启用默认值。</summary>
    [Fact]
    public async Task TextEditingPreservesWhitespaceAndIgnoresDisabledEvents()
    {
        int commits = 0;
        string? value = null;
        var disabled = Create(null, next => { commits++; value = next; });
        await Call(disabled, "ChangeTextAsync", "延迟事件");
        Assert.Equal(0, commits);
        var enabled = Create(string.Empty, next => { commits++; value = next; });
        await Call(enabled, "ChangeTextAsync", "  原文  ");
        Assert.Equal("  原文  ", value);
        Assert.Equal(1, commits);
    }

    private static ParameterDefaultValueInput Create(string? value, Action<string?> commit)
    {
        ParameterDefaultValueInput input = new();
        typeof(ParameterDefaultValueInput).GetProperty(nameof(ParameterDefaultValueInput.Value))!.SetValue(input, value);
        typeof(ParameterDefaultValueInput).GetProperty(nameof(ParameterDefaultValueInput.ValueChanged))!.SetValue(input,
            EventCallback.Factory.Create<string?>(new object(), commit));
        return input;
    }

    private static Task Call(ParameterDefaultValueInput input, string method, object value) =>
        (Task)typeof(ParameterDefaultValueInput).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(input, [new ChangeEventArgs { Value = value }])!;
}
