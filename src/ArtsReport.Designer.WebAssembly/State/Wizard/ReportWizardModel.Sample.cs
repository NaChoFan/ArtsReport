using ArtsReport.Core;
using ArtsReport.Data;

namespace ArtsReport.Designer.WebAssembly.State.Wizard;

internal sealed partial class ReportWizardModel
{
    private readonly ReportDocument _owner;

    /// <summary>用户确认的单表样本，仅在提交前保留在向导草稿中。原始 JSON 不会写入报表源。</summary>
    internal ReportPreviewData? Sample { get; private set; }

    /// <summary>只有没有启用源的文档才允许直接粘贴一张表，避免清空其他表或改用未经授权的外部数据。</summary>
    /// <param name="name">准备创建的内部表名。</param>
    /// <returns>表名与当前内部名和别名都不冲突时为真。</returns>
    private bool CanImport(string name) => !_owner.DataSources.Any(source => source.Enabled ||
        string.Equals(source.Name, name, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(source.Alias, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>通过正式预览协议验证单表输入。保留新字典和临时预览的隔离，直至用户确认生成。</summary>
    /// <param name="name">用户填写的表名，只允许简单标识符。</param>
    /// <param name="json">由用户确认可供本次预览的脱敏 JSON，不读取 URL 或文件。</param>
    /// <returns>成功返回空串，失败说明修正方法，不泄露样本值。</returns>
    internal async Task<string> ReadSampleAsync(string name, string json)
    {
        if (!ReportFieldReference.CanQualifySource(name) || !name.All(c => char.IsLetterOrDigit(c) || c == '_'))
            return "表名请使用汉字、字母、数字或下划线，避开 Fields、Parameters 和 Totals。";
        if (!CanImport(name)) return "已存在同名或启用的数据源，请选择现有表或更换名称。";
        try
        {
            string envelope = ReportPreviewData.SingleTable(name, json);
            var source = new ReportDataSource { Name = name, Kind = ReportDataSourceKind.Object };
            var document = new ReportDocument { DataSources = [source] };
            var sample = ReportPreviewData.Parse(document, envelope);
            var fields = JsonDataSourceResolver.DiscoverFields(name, json);
            if (fields.Count == 0) return "请至少提供一行带有文字、数字或布尔字段的样本。";
            if (fields.Any(f => string.IsNullOrWhiteSpace(f.Name) || !f.Name.All(c => char.IsLetterOrDigit(c) || c == '_')))
                return "列名请使用汉字、字母、数字或下划线。";
            source.Fields.AddRange(fields);
            await sample.ResolveAsync(document);
            Sample = sample;
            Sources = [source];
            Choose(source);
            return "";
        }
        catch (ReportDataSourceException error) { return error.Message; }
    }
}
