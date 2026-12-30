namespace ArtsReport.Designer.WebAssembly.Components;

public partial class DesignerShell
{
    /// <summary>在用户选择另存时建议新的模型文件名。保存入口继续使用现有文件选择、宿主和模板库的授权流程。</summary>
    /// <returns>用户完成另存、下载或取消后的任务。</returns>
    private async Task SaveAdvancedMatrixJsonAsync()
    {
        if (!State.HasNativeAdvancedMatrix || State.IsBusy || _fileOperationBusy) return;
        if (!_templateFileName.EndsWith(".artsreport.json", StringComparison.OrdinalIgnoreCase))
            _templateFileName = Path.GetFileNameWithoutExtension(_templateFileName) + "-高级矩阵.artsreport.json";
        await SaveFileAsync(true);
    }

    /// <summary>仅在用户明确选择转换后生成新草稿。解除现有本地文件及模板库保存目标，保留原件。</summary>
    /// <returns>完成严格核验及副本命名，未写出任何文件。</returns>
    private async Task ConvertAdvancedMatrixCopyAsync()
    {
        if (_fileOperationBusy || State.IsBusy) return;
        _fileOperationBusy = true;
        try
        {
            if (!await State.ConvertAdvancedSumAsync()) return;
            await ResetSaveTargetAsync();
            string stem = Path.GetFileNameWithoutExtension(_templateFileName);
            _templateFileName = (string.IsNullOrWhiteSpace(stem) ? "report" : stem) + "-内置求和.frx";
            _templateContent = await State.SaveTemplateAsync(_templateFileName);
            _templateDownloadUrl = null;
            _showPreviewPanel = false;
            State.ReportFileStatus(State.ErrorMessage ?? $"已转换为内置求和。请使用“另存为”保存 {_templateFileName}。");
        }
        finally
        {
            _fileOperationBusy = false;
        }
    }
}
