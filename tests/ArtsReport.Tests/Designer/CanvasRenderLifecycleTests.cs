using ArtsReport.Tests.Fixtures;
using System.Reflection;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.Components.Canvas;
using ArtsReport.Designer.WebAssembly.State;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace ArtsReport.Tests.Designer;

/// <summary>验证 JS 回调结束后真实 Razor 渲染树的临时提示清理。</summary>
public sealed class CanvasRenderLifecycleTests
{
    /// <summary>工具箱在窗口捕获阶段提交字段，画布不会收到松手事件，必须在本次通知中移除候选框。</summary>
    /// <param name="disableField">悬停后禁用字段时，拒绝放置也应结束拖动。</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FieldDropClearsPreviewWithoutAnotherPointerEvent(bool disableField)
    {
        DesignerState state = new();
        ReportBand band = state.SelectedBand!;
        ReportDataSource source = new() { Name = "Items" };
        ReportDataField field = new() { Name = "Quantity", DataType = "Int32" };
        source.Fields.Add(field);
        state.Report.DataSources.Add(source);
        int count = band.Components.Count;
        using ServiceProvider services = new ServiceCollection().AddLogging()
            .AddSingleton(state).AddSingleton<IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using HtmlRenderer renderer = new(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            CapturedReportCanvas? canvas = null;
            var root = await renderer.RenderComponentAsync<CapturedReportCanvas>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(CapturedReportCanvas.Capture)] = (Action<CapturedReportCanvas>)(value => canvas = value) }));
            state.BeginDataFieldDrag(source, field);
            typeof(ReportCanvas).GetMethod("PreviewPaletteDrop", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(canvas, [band, new MouseEventArgs { OffsetX = 40, OffsetY = 20 }]);
            state.NotifyChanged();
            Assert.Contains("palette-drop-preview", root.ToHtmlString());

            field.Enabled = !disableField;
            state.DropPaletteItem(band, 10, 5);

            Assert.False(state.HasPendingPaletteItem);
            string html = root.ToHtmlString();
            Assert.DoesNotContain("palette-drop-preview", html);
            Assert.DoesNotContain("inserting-component", html);
            Assert.Equal(count + (disableField ? 0 : 1), band.Components.Count);
            if (disableField) Assert.NotNull(state.ErrorMessage);
            else Assert.Equal("[Items.Quantity]", Assert.IsType<TextObject>(state.SelectedComponent).Expression);
        });
    }

    /// <summary>方向键跨批次选择时同步刷新新旧选区。同分对象取图层靠前者，后续全局通知仍刷新其他批次。</summary>
    [Fact]
    public async Task NavigationRefreshesBothSelectedBatchesAndPreservesLayerOrder()
    {
        DesignerState state = new();
        ReportBand band = state.SelectedBand!;
        TextObject first = new() { Name = "First", Text = "FirstLabel", Width = 10, Height = 6 };
        band.Components.Add(first);
        for (int index = 0; index < 40; index++)
            band.Components.Add(new TextObject { Name = $"Other{index}", Left = 100, Width = 10, Height = 6 });
        TextObject next = new() { Name = "Next", Left = 20, Width = 10, Height = 6 };
        band.Components.Add(next);
        band.Components.Add(new TextObject { Name = "Tie", Left = 20, Width = 10, Height = 6 });
        state.SelectComponent(first);
        using ServiceProvider services = new ServiceCollection().AddLogging()
            .AddSingleton(state).AddSingleton<IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using HtmlRenderer renderer = new(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            CapturedReportCanvas? canvas = null;
            var root = await renderer.RenderComponentAsync<CapturedReportCanvas>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(CapturedReportCanvas.Capture)] = (Action<CapturedReportCanvas>)(value => canvas = value) }));
            first.Text = "OldSelection";
            next.Text = "NewSelection";
            ((TextObject)band.Components[20]).Text = "DeferredLabel";
            typeof(ReportCanvas).GetMethod("Navigate", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(canvas, [ComponentNavigationDirection.Right]);
            Assert.Same(next, state.SelectedComponent);
            string selected = root.ToHtmlString();
            Assert.Contains("OldSelection", selected);
            Assert.Contains("NewSelection", selected);
            Assert.DoesNotContain("DeferredLabel", selected);
            state.NotifyChanged();
            Assert.Contains("DeferredLabel", root.ToHtmlString());
        });
    }

    /// <summary>撤销等外部通知会同步预览中的变更，失败的预览也不会吞掉下一次键盘几何编辑。</summary>
    [Fact]
    public void PointerPreviewNeverDefersUnrelatedGeometryChanges()
    {
        DesignerState state = new();
        ReportBand band = state.SelectedBand!;
        int changes = 0;
        state.Changed += () => changes++;
        state.PreviewPointerGeometry(() => state.PreviewBandHeight(band, 35));
        Assert.Equal(0, changes);
        state.NotifyChanged();
        Assert.False(state.FlushPointerGeometry());
        Assert.Equal(1, changes);

        Assert.Throws<InvalidOperationException>(() =>
            state.PreviewPointerGeometry(() => throw new InvalidOperationException()));
        state.PreviewBandHeight(band, 45);
        Assert.Equal(2, changes);
        Assert.False(state.FlushPointerGeometry());
    }

    /// <summary>原生释放会补发末帧；相同坐标和轻微手抖都不能吸附几何或生成空撤销。</summary>
    [Theory]
    [InlineData("Move", 0)]
    [InlineData("Move", 1)]
    [InlineData("Resize", 0)]
    [InlineData("Resize", 1)]
    public async Task PointerSelectionPreservesGeometryAndHistory(string kind, double jitter)
    {
        DesignerState state = new();
        ReportBand band = state.SelectedBand!;
        TextObject target = new() { Name = "SelectionTarget", Left = 10, Top = 2, Width = 70, Height = 8 };
        band.Components.Add(target);
        using ServiceProvider services = new ServiceCollection().AddLogging()
            .AddSingleton(state).AddSingleton<IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using HtmlRenderer renderer = new(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            CapturedReportCanvas? canvas = null;
            await renderer.RenderComponentAsync<CapturedReportCanvas>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(CapturedReportCanvas.Capture)] = (Action<CapturedReportCanvas>)(value => canvas = value) }));
            PointerOperationKind operationKind = Enum.Parse<PointerOperationKind>(kind);
            MethodInfo begin = typeof(ReportCanvas).GetMethod("BeginPointerOperationAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            await (Task)begin.Invoke(canvas, [target, band, new PointerEventArgs { PointerId = 7, ClientX = 100, ClientY = 100 },
                operationKind, ComponentResizeHandle.BottomRight, null])!;
            Assert.Same(target, state.SelectedComponent);
            Assert.False(state.CanUndo);
            await canvas!.ContinueTrackedPointer(100 + jitter, 100 + jitter, 7);
            await canvas.EndTrackedPointer();
            Assert.Equal((10d, 2d, 70d, 8d), (target.Left, target.Top, target.Width, target.Height));
            Assert.False(state.CanUndo);
            Assert.False(state.HasUnsavedChanges);
            // 同一入口继续接受真正拖动；多帧只生成一个撤销节点，不能因防手抖修复而禁用拖动。
            await (Task)begin.Invoke(canvas, [target, band, new PointerEventArgs { PointerId = 8, ClientX = 100, ClientY = 100 },
                operationKind, ComponentResizeHandle.BottomRight, null])!;
            int changes = 0;
            state.Changed += () => changes++;
            await canvas.ContinueTrackedPointer(132, 116, 8);
            await canvas.ContinueTrackedPointer(148, 124, 8);
            Assert.Equal(0, changes);
            await canvas.EndTrackedPointer();
            Assert.Equal(1, changes);
            Assert.NotEqual((10d, 2d, 70d, 8d), (target.Left, target.Top, target.Width, target.Height));
            Assert.True(state.CanUndo);
            Assert.True(state.HasUnsavedChanges);
            await state.UndoAsync();
            ReportComponent restored = state.SelectedBand!.Components.Single(item => item.Name == "SelectionTarget");
            Assert.Equal((10d, 2d, 70d, 8d), (restored.Left, restored.Top, restored.Width, restored.Height));
            Assert.False(state.CanUndo);
        });
    }

    /// <summary>松手回调应立即移除尺寸浮层，无需后续点击触发重绘。</summary>
    [Fact]
    public async Task PointerEndRendersWithoutStaleResizeHud()
    {
        DesignerState state = new();
        using ServiceProvider services = new ServiceCollection().AddLogging()
            .AddSingleton(state).AddSingleton<IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using HtmlRenderer renderer = new(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            CapturedReportCanvas? canvas = null;
            var root = await renderer.RenderComponentAsync<CapturedReportCanvas>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(CapturedReportCanvas.Capture)] = (Action<CapturedReportCanvas>)(value => canvas = value) }));
            Assert.NotNull(canvas);
            // 仅注入已存在的尺寸预览状态，使用生产结束回调及真实渲染器验证可见结果。
            ComponentResizeHud hud = new(10, 20, 5, 40, 15, "右下缩放");
            typeof(ReportCanvas).GetField("_resizeHud", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(canvas, hud);
            state.NotifyChanged();
            Assert.Contains("component-operation-hud", root.ToHtmlString());
            await canvas!.EndTrackedPointer();
            Assert.DoesNotContain("component-operation-hud", root.ToHtmlString());

            state.BeginComponentToolDrag(DesignerToolKind.Text);
            typeof(ReportCanvas).GetMethod("PreviewPaletteDrop", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(canvas, [state.SelectedBand!, new MouseEventArgs { OffsetX = 40, OffsetY = 20 }]);
            state.NotifyChanged();
            Assert.Contains("palette-drop-preview", root.ToHtmlString());
            // 工具箱完成/取消走状态通知，不经过画布的 pointerup，也必须移除旧候选框。
            state.CancelPaletteDrag();
            Assert.DoesNotContain("palette-drop-preview", root.ToHtmlString());
        });
    }

    /// <summary>跨多个渲染批次拖动时只更新活动批次。用未通知的文字变化标记静止渲染树。</summary>
    /// <param name="undoDuringMove">是否在松手前撤销，模拟文档替换后收到旧指针末帧。</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PointerFramesReuseUnrelatedComponentTreesUntilRelease(bool undoDuringMove)
    {
        DesignerState state = new();
        ReportBand band = state.SelectedBand!;
        TextObject stationary = new() { Name = "Stationary", Text = "BeforeFrame", Width = 30, Height = 6 };
        band.Components.Add(stationary);
        for (int index = 0; index < 40; index++)
            band.Components.Add(new TextObject { Name = $"Filler{index}", Left = 60, Width = 30, Height = 6 });
        TextObject target = new() { Name = "Target", Text = "Active", Left = 10, Top = 2, Width = 30, Height = 6 };
        band.Components.Add(target);

        using ServiceProvider services = new ServiceCollection().AddLogging()
            .AddSingleton(state).AddSingleton<IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using HtmlRenderer renderer = new(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            CapturedReportCanvas? canvas = null;
            var root = await renderer.RenderComponentAsync<CapturedReportCanvas>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(CapturedReportCanvas.Capture)] = (Action<CapturedReportCanvas>)(value => canvas = value) }));
            MethodInfo begin = typeof(ReportCanvas).GetMethod("BeginPointerOperationAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            await (Task)begin.Invoke(canvas, [target, band, new PointerEventArgs { PointerId = 12, ClientX = 100, ClientY = 100 },
                PointerOperationKind.Move, ComponentResizeHandle.BottomRight, null])!;
            stationary.Text = "AfterRelease";
            target.Text = "ActiveFrame";
            await canvas!.ContinueTrackedPointer(132, 100, 12);
            string frame = root.ToHtmlString();
            Assert.Contains("component-drag-ghost", frame);
            Assert.Contains("ActiveFrame", frame);
            Assert.Contains("BeforeFrame", frame);
            Assert.DoesNotContain("AfterRelease", frame);

            if (undoDuringMove)
            {
                double lastLeft = target.Left;
                await state.UndoAsync();
                Assert.DoesNotContain("component-drag-ghost", root.ToHtmlString());
                await canvas.ContinueTrackedPointer(190, 100, 12);
                Assert.Equal(lastLeft, target.Left);
                Assert.Equal(10d, state.SelectedBand!.Components.Single(component => component.Name == "Target").Left);
                Assert.False(state.CanUndo);
                Assert.True(state.CanRedo);
            }
            await canvas.EndTrackedPointer();
            string released = root.ToHtmlString();
            Assert.DoesNotContain("component-drag-ghost", released);
            Assert.Contains("AfterRelease", released);
            Assert.DoesNotContain("BeforeFrame", released);
        });
    }
}
