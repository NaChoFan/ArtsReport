using ArtsReport.Core;

namespace ArtsReport.Integration;

public partial class Report
{
    /// <summary>读取运行中当前行的限定列名（数据源.字段），按已声明类型转换null为0/false/空串等；未运行、没有当前行/源或未知列返回null，不猜其他表第一行。</summary>
    public object? GetColumnValue(string complexName) => ReadColumnValue(complexName, true);

    /// <summary>读取运行中当前行的限定列名，保留null；支持字段/源别名及已启用父关系，不隐式启用数据源或执行新查询。</summary>
    public object? GetColumnValueNullable(string complexName) => ReadColumnValue(complexName, false);

    private object? ReadColumnValue(string complexName, bool convertNull)
    {
        ThrowIfDisposed();
        if (!_isRunning || _scriptContext?.CurrentRow is null || string.IsNullOrWhiteSpace(complexName)) return null;
        ReportColumnReference? column = ReportColumnReference.Resolve(Document, _scriptContext, complexName.Trim());
        if (column is null) return null;
        object? value = _scriptContext.GetCurrentFieldValue(column.ValuePath);
        return ReportColumnValueConverter.Convert(value, column.Field.DataType, convertNull);
    }
}
