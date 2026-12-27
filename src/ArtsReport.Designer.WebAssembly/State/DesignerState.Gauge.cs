using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>通过统一插入事务创建仪表，名称、撤销和选中行为与其他组件一致。</summary>
    internal void AddGauge() => AddComponent(new GaugeObject
    {
        Name = CreateComponentName("Gauge"), Left = 5, Top = 1, Width = 42, Height = 23,
    });
}
