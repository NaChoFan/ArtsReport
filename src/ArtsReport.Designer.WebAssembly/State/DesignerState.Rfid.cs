using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>通过统一的插入和撤销事务创建具有 96 位示例 EPC 的标签，不设置任何设备授权。</summary>
    internal void AddRfid() => AddComponent(new RFIDLabel
    {
        Name = CreateComponentName("RFIDLabel"), Left = 5, Top = 1, Width = 60, Height = 12,
        EpcBank = { Data = "000000000000000000000001" },
    });

    /// <summary>同步更新显式表达式和当前数据源的纯字段路径，静态编码值保持原样。</summary>
    /// <param name="label">所属标签。</param>
    /// <param name="source">数据源名。</param>
    /// <param name="oldName">原字段名。</param>
    /// <param name="newName">新字段名。</param>
    private static void RenameRfidFields(RFIDLabel label, string source, string oldName, string newName)
    {
        foreach (var bank in new[] { label.EpcBank, label.UserBank })
        {
            bank.Expression = RenameFieldExpression(bank.Expression, oldName, newName);
            if (string.Equals(bank.DataColumn, oldName, StringComparison.OrdinalIgnoreCase)) bank.DataColumn = newName;
            else if (string.Equals(bank.DataColumn, $"{source}.{oldName}", StringComparison.OrdinalIgnoreCase))
                bank.DataColumn = $"{source}.{newName}";
        }
    }
}
