using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    private readonly MatrixPreviewState _matrixPreview = new();

    /// <summary>只接受刚生成的预览登记的矩阵操作。刷新沿用临时表单输入，不会污染设计稿和撤销记录。</summary>
    /// <param name="command">上一个有效预览中的不透明命令标识。</param>
    /// <returns>完成矩阵交互与预览刷新的任务。</returns>
    internal async Task HandleTableCommandAsync(string command)
    {
        if (!IsBusy && !string.IsNullOrWhiteSpace(command) && _matrixPreview.Execute(command))
            await RefreshInteractivePreviewAsync();
    }

    /// <summary>将高级轴及显示设置一次写入已选中的交叉表。保留字段、数据源、值格式和已有外观。</summary>
    /// <param name="matrix">当前选中且仍属于设计稿的交叉表。</param>
    /// <param name="options">脱离设计稿独立编辑的选项，空值表示取消高级行为。</param>
    /// <param name="stepped">是否以父组在前的阶梯方式显示两级行。</param>
    /// <returns>成功写入为真，失效选区或不兼容的分组组合返回假。</returns>
    internal bool ApplyAdvancedMatrix(MatrixObject matrix, MatrixAdvancedOptions? options, bool stepped)
    {
        if (IsBusy || matrix.IsLocked || !CanApplyConditionDraft(Report, matrix)) return false;
        int rows = matrix.RowDimensions.Count != 0 ? matrix.RowDimensions.Count : string.IsNullOrWhiteSpace(matrix.RowExpression) ? 0 : 1;
        int columns = matrix.ColumnDimensions.Count != 0 ? matrix.ColumnDimensions.Count : string.IsNullOrWhiteSpace(matrix.ColumnExpression) ? 0 : 1;
        if (options is not null)
        {
            if (options.TopCount is < 0 or > 10000 || !double.IsFinite(options.WrappedGap) || options.WrappedGap < 0
                || !double.IsFinite(options.TrendHeight) || options.TrendHeight <= 0)
            {
                SetError("排名个数需在 0 至 10000 之间，折行间距不能为负，趋势图高度必须大于零。");
                return false;
            }
            bool parallel = !string.IsNullOrWhiteSpace(options.SecondaryExpression);
            if (columns != 1 || rows is < 1 or > 2 || rows != 2 && (stepped || options.AllowRowCollapse || options.CollapseChildren)
                || !stepped && (parallel || options.ShowTrend || options.ShowProgress || options.NumberChildren || options.ShowItemCount)
                || parallel && (options.ShowProgress || options.ShowTrend)
                || matrix.ColumnComparisons.Count != 0 || matrix.RowMeasures.Count > 0 && (stepped || parallel || options.AllowSort || options.AllowColumnCollapse))
            {
                SetError("高级分组需要一个列维度。并列排名和趋势图请分别使用两级阶梯行、单个指标，不与比较列混用。");
                return false;
            }
        }
        CaptureEditSnapshot();
        matrix.Advanced = options?.Clone();
        matrix.SteppedRows = stepped;
        if (stepped || options?.AllowRowCollapse == true || options?.CollapseChildren == true
            || options?.AllowSort == true && rows == 2 && matrix.ShowSubtotals)
        {
            matrix.UseNativeRowHeaders = true;
            matrix.ShowSubtotals = true;
            matrix.MergeRowHeaders = !stepped;
        }
        if (options is not null)
        {
            matrix.HorizontalPagination = true;
            if (options.ShowProgress || options.ShowTrend) matrix.ShowColumnTotals = true;
            if (options.AllowColumnCollapse) matrix.ShowRowTotals = true;
        }
        MarkChanged();
        return true;
    }
}
