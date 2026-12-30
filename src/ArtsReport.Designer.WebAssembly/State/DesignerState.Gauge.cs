using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>通过统一插入事务创建仪表，名称、撤销和选中行为与其他组件一致。</summary>
    internal void AddGauge() => AddComponent(new GaugeObject
    {
        Name = CreateComponentName("Gauge"), Left = 5, Top = 1, Width = 42, Height = 23,
    });

    /// <summary>在仪表仍被选中时提交一次可撤销的读数、数据绑定或外观修改。</summary>
    /// <param name="gauge">打开属性面板时的仪表。</param>
    /// <param name="change">经过输入校验的修改。</param>
    internal void EditGauge(GaugeObject gauge, Action<GaugeObject> change)
    {
        if (IsBusy || gauge.IsLocked || SelectedComponent != gauge) return;
        CaptureEditSnapshot();
        change(gauge);
        MarkChanged();
    }
}
