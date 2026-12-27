using System.Reflection;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace ArtsReport.Tests.Designer.Expressions;

/// <summary>候选片段在等选区时可能失效，不能仅靠原Report/选择身份授权；仍只读元数据。</summary>
public sealed class ExpressionCandidateDictionaryTests
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static void Set(object target, string name, object? value) => target.GetType().GetProperty(name, Flags)!.SetValue(target, value);
    private static object? Call(object target, string name, params object[] args) => target.GetType().GetMethod(name, Flags)!.Invoke(target, args);
    private static object? Field(object target, string name) => target.GetType().GetField(name, Flags)!.GetValue(target);

    /// <summary>删除、禁用、改名及重名改变候选片段后，迟到选区不能插入原字段/参数。</summary>
    [Theory]
    [InlineData("fieldRemoved")][InlineData("fieldDisabled")][InlineData("sourceDisabled")][InlineData("fieldRenamed")]
    [InlineData("parameterRemoved")][InlineData("parameterRenamed")][InlineData("ambiguous")]
    public async Task ChangedDictionaryRejectsPendingCandidate(string kind)
    {
        var (state, editor, javascript) = Create(); using (editor)
        {
            string snippet = kind.StartsWith("parameter", StringComparison.Ordinal) ? "[Parameters.Threshold]" : "[Rows.Amount]";
            Task insert = (Task)Call(editor, "InsertAsync", snippet)!;
            var source = state.Report.DataSources[0]; var field = source.Fields[0];
            switch (kind)
            {
                case "fieldRemoved": source.Fields.Clear(); break;
                case "fieldDisabled": field.Enabled = false; break;
                case "sourceDisabled": source.Enabled = false; break;
                case "fieldRenamed": field.Name = "Total"; break;
                case "parameterRemoved": state.Report.Parameters.Clear(); break;
                case "parameterRenamed": state.Report.Parameters[0].Name = "Limit"; break;
                case "ambiguous": field.Path = "A.Amount"; source.Fields.Add(new() { Name = "Amount", Path = "B.Amount" }); break;
            }
            string before = await state.CaptureSavePointAsync(); javascript.Reply.SetResult([0, 1]); await insert;
            Assert.Equal("1", Assert.IsType<DesignerExpressionDraft>(Field(editor, "_draft")).Text);
            Assert.Contains("候选", Assert.IsType<string>(Field(editor, "_interactionError")));
            Assert.Equal(before, await state.CaptureSavePointAsync());
        }
    }

    /// <summary>点击旧界面候选时字典已经失效，也应在请求浏览器选区前拒绝。</summary>
    [Fact]
    public async Task CandidateUnavailableBeforeRequestDoesNotCallBrowser()
    {
        var (state, editor, javascript) = Create(); using (editor)
        {
            state.Report.DataSources[0].Fields.Clear(); javascript.Reply.SetResult([0, 1]);
            await (Task)Call(editor, "InsertAsync", "[Rows.Amount]")!;
            Assert.Equal(0, javascript.Calls); Assert.Equal("1", Assert.IsType<DesignerExpressionDraft>(Field(editor, "_draft")).Text);
        }
    }

    /// <summary>目录仍有效时修改搜索过滤不能取消插入，搜索只控制展示而不控制绑定权限。</summary>
    [Fact]
    public async Task SearchFilterDoesNotInvalidateExistingCandidate()
    {
        var (_, editor, javascript) = Create(); using (editor)
        {
            Task insert = (Task)Call(editor, "InsertAsync", "[Rows.Amount]")!;
            editor.GetType().GetField("_search", Flags)!.SetValue(editor, "不会命中的搜索");
            javascript.Reply.SetResult([0, 1]); await insert;
            Assert.Equal("[Rows.Amount]", Assert.IsType<DesignerExpressionDraft>(Field(editor, "_draft")).Text);
        }
    }

    /// <summary>无关显示名修改不改变片段，保留合法候选插入。</summary>
    [Fact]
    public async Task UnrelatedMetadataChangeStillAllowsCandidate()
    {
        var (state, editor, javascript) = Create(); using (editor)
        {
            Task insert = (Task)Call(editor, "InsertAsync", "[Rows.Amount]")!;
            state.Report.Parameters[0].DisplayName = "仅显示说明"; javascript.Reply.SetResult([0, 1]); await insert;
            Assert.Equal("[Rows.Amount]", Assert.IsType<DesignerExpressionDraft>(Field(editor, "_draft")).Text);
        }
    }

    /// <summary>作者重新启用字段后可重试，合法插入清除旧局部提示，不需要重建或提交模板。</summary>
    [Fact]
    public async Task RestoredCandidateCanRetryWithoutLosingDraft()
    {
        var (state, editor, javascript) = Create(); using (editor)
        {
            Task insert = (Task)Call(editor, "InsertAsync", "[Rows.Amount]")!;
            var field = state.Report.DataSources[0].Fields[0]; field.Enabled = false;
            javascript.Reply.SetResult([0, 1]); await insert;
            Assert.Equal("1", Assert.IsType<DesignerExpressionDraft>(Field(editor, "_draft")).Text); Assert.NotNull(Field(editor, "_interactionError"));
            field.Enabled = true; await (Task)Call(editor, "InsertAsync", "[Rows.Amount]")!;
            Assert.Equal("[Rows.Amount]", Assert.IsType<DesignerExpressionDraft>(Field(editor, "_draft")).Text);
            Assert.Null(Field(editor, "_interactionError")); Assert.Equal(2, javascript.Calls);
        }
    }

    /// <summary>字段路径更新后保留编辑草稿，且后端样例求值器按新路径校验字段。</summary>
    [Fact]
    public async Task SchemaRerenderClearsSampleAndResamplesNewPath()
    {
        var (state, editor, _) = Create(); using (editor)
        {
            Call(editor, "EditDraft", new ChangeEventArgs { Value = "[Rows.Amount] + 1" });
            Assert.Equal("4", (await DesignerExpressionSample.EvaluateAsync(state.Report, "Rows", "[Rows.Amount] + 1", "{\"Amount\":3}")).DisplayValue);
            state.UpdateDataField(state.Report.DataSources[0].Fields[0], item => item.Path = "金额(元)"); Call(editor, "OnParametersSet");
            Assert.NotNull(Field(editor, "_draft"));
            Assert.False((await DesignerExpressionSample.EvaluateAsync(state.Report, "Rows", "[Rows.Amount] + 1", "{\"Amount\":3}")).Succeeded);
            Assert.Equal("8", (await DesignerExpressionSample.EvaluateAsync(state.Report, "Rows", "[Rows.Amount] + 1", "{\"金额(元)\":7}")).DisplayValue);
        }
    }

    private static (DesignerState State, ExpressionEditor Editor, PendingSelection JavaScript) Create()
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); state.Report.DataSources.Add(new() { Name = "Rows", Fields = [new() { Name = "Amount", DataType = "Decimal" }] });
        state.Report.Parameters.Clear(); state.Report.Parameters.Add(new() { Name = "Threshold", DataType = "String", DefaultValue = "2" });
        var page = state.Report.Pages[0]; page.Bands.Clear(); TextObject text = new() { Expression = "1" };
        ReportBand band = new() { Kind = ReportBandKind.Data, DataSourceName = "Rows", Components = [text] }; page.Bands.Add(band); state.SelectBand(band); state.SelectComponent(text);
        ExpressionEditor editor = new(); PendingSelection javascript = new(); Set(editor, "State", state); Set(editor, "JavaScript", javascript);
        Set(editor, "Value", "1"); Set(editor, "DataSourceName", "Rows"); Call(editor, "Open"); return (state, editor, javascript);
    }

    private sealed class PendingSelection : IJSRuntime
    {
        public TaskCompletionSource<int[]> Reply { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls { get; private set; }
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) { Calls++; return new((Task<T>)(object)Reply.Task); }
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => InvokeAsync<T>(identifier, args);
    }
}
