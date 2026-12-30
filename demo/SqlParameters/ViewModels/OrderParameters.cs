namespace Demo.SqlParameters.ViewModels;

/// <summary>保存窗体中的两个业务条件，让设计、预览和打印使用同一组参数。</summary>
internal sealed class OrderParameters
{
    /// <summary>本次查看的订单编号。示例库中有 1001 和 1002 两张订单。</summary>
    public int OrderId { get; set; } = 1001;

    /// <summary>单行商品数量的下限，单位为件。界面从 1 件起，超过所有行时明细为空。</summary>
    public int MinQuantity { get; set; } = 1;

    /// <summary>仅控制设计器取数。默认执行模板 SQL，选中后由宿主直接提供模拟表，预览和打印不受影响。</summary>
    public bool UseSampleData { get; set; }
}
