using System.Reflection;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace ArtsReport.Tests.Designer;

/// <summary>验证属性数值从输入草稿到选中组件的完整提交路径，包括撤销和切换对象的边界。</summary>
public sealed class ComponentGeometryInputTests
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    /// <summary>连续输入小数后回车再失焦只提交一次；精确坐标和细线原有尺寸不受网格影响。</summary>
    [Fact]
    public async Task EnterThenBlurCommitsOnceWithoutSnappingOrResizing()
    {
        var (state, line) = CreateSelection();
        ComponentGeometryInput input = CreateInput(state, "UpdateLeft");
        Invoke(input, "Edit", "1");
        Invoke(input, "Edit", "12");
        Invoke(input, "Edit", "12.125");
        Assert.False(state.CanUndo);
        Assert.Equal(3, line.Left);
        Invoke(input, "HandleKey", new KeyboardEventArgs { Key = "Enter" });
        Assert.Equal(12.125, line.Left);
        Assert.Equal(.8, line.Width);
        Assert.Equal(.2, line.Height);
        Invoke(input, "Finish");
        await state.UndoAsync();
        Assert.False(state.CanUndo);
        Assert.Equal(3, Assert.IsType<LineObject>(state.SelectedComponent).Left);
        await state.RedoAsync();
        Assert.Equal(12.125, Assert.IsType<LineObject>(state.SelectedComponent).Left);
    }

    /// <summary>空值、无效数值和超出直接容器的修改提示错误；相同值保持静默，均不创建快照。</summary>
    /// <param name="method">属性面板的提交回调名。</param>
    /// <param name="text">准备提交的文本。</param>
    /// <param name="invalid">是否应在当前输入旁显示提示。</param>
    [Theory]
    [InlineData("UpdateLeft", "", true)]
    [InlineData("UpdateTop", "-1", true)]
    [InlineData("UpdateTop", "10", true)]
    [InlineData("UpdateWidth", "-3.1", true)]
    [InlineData("UpdateWidth", "18", true)]
    [InlineData("UpdateHeight", "1e999", true)]
    [InlineData("UpdateHeight", "0.2", false)]
    public void InvalidOrUnchangedValuesDoNotEdit(string method, string text, bool invalid)
    {
        var (state, line) = CreateSelection();
        ComponentGeometryInput input = CreateInput(state, method);
        Invoke(input, "Edit", text);
        Invoke(input, "Finish");
        Assert.Equal(invalid, typeof(ComponentGeometryInput).GetField("_error", Instance)!.GetValue(input) is not null);
        Assert.Equal((3d, 2d, .8, .2), (line.Left, line.Top, line.Width, line.Height));
        Assert.False(state.HasUnsavedChanges);
        Assert.False(state.CanUndo);
    }

    /// <summary>取消、锁定或先切换选择后才收到失焦时，旧输入不能改写任何对象。</summary>
    [Fact]
    public void EscapeLockAndLateBlurDiscardDraft()
    {
        var (state, line) = CreateSelection();
        ComponentGeometryInput input = CreateInput(state, "UpdateWidth");
        Invoke(input, "Edit", "9");
        Invoke(input, "HandleKey", new KeyboardEventArgs { Key = "Escape" });
        Invoke(input, "Finish");
        Invoke(input, "Edit", "10");
        line.IsLocked = true;
        Invoke(input, "Finish");
        line.IsLocked = false;
        Invoke(input, "Edit", "11");
        TextObject next = new() { Width = 20 };
        state.SelectedBand!.Components.Add(next);
        state.SelectComponent(next);
        Invoke(input, "Finish");
        Assert.False(state.CanUndo);
        Assert.Equal(.8, line.Width);
        Assert.Equal(20, next.Width);
    }

    /// <summary>直接失焦可以改宽，不改变其它轴，即使原有高度低于画布缩放时的最小高度。</summary>
    [Fact]
    public void BlurPreservesTheOtherAxis()
    {
        var (state, line) = CreateSelection();
        ComponentGeometryInput input = CreateInput(state, "UpdateWidth");
        Invoke(input, "Edit", "16.75");
        Invoke(input, "Finish");
        Assert.True(state.CanUndo);
        Assert.Equal((3d, 2d, 16.75, .2), (line.Left, line.Top, line.Width, line.Height));
    }

    /// <summary>实际属性输入允许一个零轴和反向端点，不能把直线改成点或将反向端点移出容器。</summary>
    [Fact]
    public void SignedMeasurementsAreCheckedAtBothEndpoints()
    {
        var (state, line) = CreateSelection();
        ComponentGeometryInput width = CreateInput(state, "UpdateWidth");
        Invoke(width, "Edit", "0");
        Invoke(width, "Finish");
        Assert.Equal(0, line.Width);
        ComponentGeometryInput height = CreateInput(state, "UpdateHeight");
        Invoke(height, "Edit", "0");
        Invoke(height, "Finish");
        Assert.Equal(.2, line.Height);
        Invoke(height, "Edit", "-2");
        Invoke(height, "Finish");
        Assert.Equal(-2, line.Height);
        ComponentGeometryInput top = CreateInput(state, "UpdateTop");
        Invoke(top, "Edit", "1");
        Invoke(top, "Finish");
        Assert.Equal(2, line.Top);
    }

    /// <summary>毫米展示去除 IEEE 754 浮点尾数噪声，保留四位以内有效小数并规范负零。</summary>
    [Theory]
    [InlineData(95.00000000000001, "95")]
    [InlineData(30.000000000000004, "30")]
    [InlineData(7.500000000000001, "7.5")]
    [InlineData(12.125, "12.125")]
    [InlineData(-0.0, "0")]
    public void DisplayTextFormatsMillimetersWithoutFloatingPointNoise(double value, string expected)
    {
        var (state, _) = CreateSelection();
        ComponentGeometryInput input = CreateInput(state, "UpdateLeft");
        ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(input.Value)] = value }).SetParameterProperties(input);
        string actual = Assert.IsType<string>(typeof(ComponentGeometryInput).GetProperty("DisplayText", Instance)!.GetValue(input));
        Assert.Equal(expected, actual);
    }

    /// <summary>建立不含既有撤销记录的容器和细线，并启用网格以暴露意外吸附。</summary>
    /// <returns>设计状态和待编辑的子组件。</returns>
    private static (DesignerState State, LineObject Line) CreateSelection()
    {
        DesignerState state = new() { IsGridSnapEnabled = true };
        LineObject line = new() { Left = 3, Top = 2, Width = .8, Height = .2, Name = "FineLine" };
        state.SelectedBand!.Components.Add(new ContainerObject { Width = 20, Height = 10, Components = [line] });
        state.SelectComponent(line);
        return (state, line);
    }

    /// <summary>将独立输入框接到真实的属性提交回调，避免为单元测试新增生产公开接口。</summary>
    /// <param name="state">输入框与面板共享的设计状态。</param>
    /// <param name="method">位置或尺寸字段对应的回调名。</param>
    /// <returns>可接收模拟输入、按键和失焦的组件。</returns>
    private static ComponentGeometryInput CreateInput(DesignerState state, string method)
    {
        PropertyInspector inspector = new();
        ComponentGeometryInput input = new();
        typeof(PropertyInspector).GetProperty("State", Instance)!.SetValue(inspector, state);
        typeof(ComponentGeometryInput).GetProperty("State", Instance)!.SetValue(input, state);
        ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(input.Target)] = state.SelectedComponent,
            [nameof(input.Commit)] = typeof(PropertyInspector).GetMethod(method, Instance)!.CreateDelegate<Func<ChangeEventArgs, string?>>(inspector),
        }).SetParameterProperties(input);
        return input;
    }

    /// <summary>按浏览器事件顺序调用实际的组件回调。</summary>
    /// <param name="input">接收事件的组件。</param>
    /// <param name="method">私有回调名称。</param>
    /// <param name="args">回调参数。</param>
    private static void Invoke(ComponentGeometryInput input, string method, params object[] args) =>
        typeof(ComponentGeometryInput).GetMethod(method, Instance)!.Invoke(input, args);
}
