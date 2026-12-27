using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>新建图表、交叉表等示例组件沿用首个可用源，未设置可用源时留空。</summary>
    private string? DefaultComponentSource() =>
        Report.DataSources.FirstOrDefault(source => source.Enabled && ReportFieldReference.CanQualifySource(source.Name))?.Name;

    /// <summary>为数据面板和属性下拉框显示别名，同时保留用于绑定的内部名称。</summary>
    /// <param name="source">当前报表字典中的数据源。</param>
    /// <returns>别名为空或与内部名相同时只显示一次名称。</returns>
    internal static string DisplayDataSourceName(ReportDataSource source) =>
        string.IsNullOrWhiteSpace(source.Alias) || source.Alias == source.Name ? source.Name : $"{source.Alias} ({source.Name})";

    /// <summary>显示数据带实际声明的行源，保留失效引用以便在属性中修正，不按别名或同名字段推断。</summary>
    /// <param name="band">画布或属性面板中的数据带。</param>
    /// <returns>匹配的字典项和用于显示的源名。未绑定或未定义时仅返回状态说明，禁用时保留字典项。</returns>
    internal (ReportDataSource? Source, string Label) GetDataBandBinding(ReportBand band)
    {
        if (string.IsNullOrWhiteSpace(band.DataSourceName)) return (null, "未绑定数据源");
        return Report.FindDataSource(band.DataSourceName) switch
        {
            null => (null, $"{band.DataSourceName}（未定义）"),
            { Enabled: false } source => (source, $"{source.Name}（已禁用）"),
            var source => (source, source.Name),
        };
    }

    /// <summary>在文本属性旁说明同源字段的行源。跳过字面量、页眉和其他表的字段。</summary>
    /// <returns>当前数据带与源的对应关系，无当前行引用时返回空。</returns>
    internal string? GetSelectedTextFieldBinding()
    {
        if (SelectedBand is not { Kind: ReportBandKind.Data } band ||
            SelectedComponent is not TextObject { AllowExpressions: true } text ||
            !TextExpressions(text.Expression, text.Text, text.Brackets)
                .Any(fragment => DesignerExpressionReferences.FieldPaths(
                    DesignerExpressionReferences.AsCurrentRow(Report, fragment.Code, band.DataSourceName)).Count > 0))
            return null;

        var (source, label) = GetDataBandBinding(band);
        return source is { Enabled: true }
            ? $"{band.Name} · 取自「{label}」当前行"
            : $"{band.Name} · {label}，请为数据带选择可用的数据源";
    }

    /// <summary>从属性下拉框切换当前数据带的行源。绑定走拖放共用入口，显式清空单独记录一次撤销，保留带内表达式。</summary>
    /// <param name="name">字典内部名，空值表示解除绑定。</param>
    internal void ChangeSelectedDataBandSource(string? name)
    {
        if (SelectedBand is not { Kind: ReportBandKind.Data } band) return;
        if (!string.IsNullOrWhiteSpace(name))
        {
            if (Report.FindDataSource(name) is { } source) BindDataSourceToBand(source, band);
            else SetError("数据源已不存在，请重新选择。");
            return;
        }
        if (string.IsNullOrWhiteSpace(band.DataSourceName)) return;
        CaptureEditSnapshot();
        band.DataSourceName = null;
        StatusMessage = $"已解除 {band.Name} 的数据源绑定。";
        MarkChanged();
    }

    /// <summary>字段放置前检查归属和引用能否明确表示来源，失败时不修改组件、绑定或撤销栈。</summary>
    /// <param name="source">拖放或单击的来源表。</param>
    /// <param name="field">来源表内的实际字段。</param>
    /// <param name="band">接收组件的报表带。</param>
    /// <returns>允许放置时返回真，否则发布面向作者的诊断。</returns>
    private bool CanPlaceDataField(ReportDataSource source, ReportDataField field, ReportBand band)
    {
        if (!Report.Pages.Any(page => page.Bands.Contains(band)) || !Report.DataSources.Contains(source) ||
            !source.Fields.Contains(field) || !source.Enabled || !field.Enabled || string.IsNullOrWhiteSpace(field.Name) ||
            string.IsNullOrWhiteSpace(source.Name))
        {
            SetError("数据源或字段不可用，未添加组件。");
            return false;
        }
        // 保留前缀会被解释为当前行、参数或汇总，不能让字段引用读错来源。
        if (!ReportFieldReference.CanQualifySource(source.Name))
        {
            SetError($"数据源「{source.Name}」的名称与表达式语法冲突，请修改内部名称后再引用。");
            return false;
        }
        return true;
    }
}
