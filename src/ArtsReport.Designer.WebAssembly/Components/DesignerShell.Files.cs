using System.Text;
using System.Xml;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Export.Word.Import;
using ArtsReport.Serialization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;

namespace ArtsReport.Designer.WebAssembly.Components;

/// <summary>封装浏览器模板文件工作流；文件读取与模型解析分别由 UI 和统一状态层负责。</summary>
public partial class DesignerShell
{
    private const long MaximumTemplateBytes = 20 * 1024 * 1024;
    private ReportWizard? _wizard;
    private ElementReference _moreFileToolsDialog;
    private ElementReference _draftDialog;
    private ElementReference _downloadDialog;
    private ElementReference _sourceDialog;
    private long _openInputVersion;
    private bool _fileOperationBusy;
    private string? _templateDownloadUrl;
    private string _downloadFileName = string.Empty;
    private string? _saveTargetId;
    private string? _saveTargetName;

    /// <summary>保存已有授权目标或选择新目标；只在流关闭成功后登记保存点。</summary>
    private async Task SaveFileAsync(bool saveAs)
    {
        if (_hostSavingEnabled) { await SaveHostedTemplateAsync(saveAs); return; }
        if (_fileOperationBusy || State.IsBusy) return;
        if (SaveToLibrary) { await RequestLibrarySaveAsync(saveAs); return; }
        _fileOperationBusy = true;
        string? pendingId = null;
        try
        {
            string? targetId = _saveTargetId;
            string? targetName = _saveTargetName;
            if (saveAs || targetId is null)
            {
                SaveTarget result = await JavaScript.InvokeAsync<SaveTarget>("artsReportFiles.choose", _templateFileName);
                if (result.Status == "cancelled") { State.ReportFileStatus("已取消保存，当前报表未改变。"); return; }
                if (result.Status == "unsupported")
                {
                    await OpenFileDialogAsync(_downloadDialog, "当前环境不支持系统保存，可下载模板副本。");
                    return;
                }
                if (result.Status != "selected" || result.Id is null || result.Name is null)
                    throw new InvalidOperationException("未取得有效的保存目标。");
                targetId = pendingId = result.Id;
                targetName = result.Name;
            }
            // 用对话框最终文件名选择序列化器，允许用户把 JSON 改为 XML/FRX。
            string snapshot = await State.CaptureSavePointAsync();
            string content = await State.SaveTemplateAsync(targetName!);
            if (State.ErrorMessage is not null) { State.ReportFileStatus(State.ErrorMessage); return; }
            await JavaScript.InvokeVoidAsync("artsReportFiles.write", targetId, content);
            string? previousId = _saveTargetId;
            _saveTargetId = targetId;
            _saveTargetName = _templateFileName = targetName!;
            _localTemplate = true;
            pendingId = null;
            bool clean = await State.ConfirmFileSavedAsync(snapshot);
            State.ReportFileStatus(clean ? $"已保存到 {targetName}。" : "文件已保存，但当前报表还有后续修改。");
            if (previousId is not null && previousId != targetId) await JavaScript.InvokeVoidAsync("artsReportFiles.release", previousId);
        }
        catch (Exception exception) when (exception is JSException or InvalidOperationException)
        {
            State.ReportFileStatus($"保存失败：{exception.Message}。当前修改已保留，可重试或下载模板。");
        }
        finally
        {
            _fileOperationBusy = false;
            if (pendingId is not null)
            {
                try { await JavaScript.InvokeVoidAsync("artsReportFiles.release", pendingId); }
                catch (JSException) { /* 页面卸载时不让句柄清理失败覆盖原始保存错误。 */ }
            }
        }
    }

    /// <summary>新建或成功打开另一份文档后清除旧文件授权，防止下一次保存覆盖上一份报表。</summary>
    /// <param name="local">是否来自本地文件或手工恢复；服务器新建及打开时为否。</param>
    private async Task ResetSaveTargetAsync(bool local = true)
    {
        if (_library is not null)
        {
            _library.Current = null;
            State.ClearTemplateHistory();
        }
        _localTemplate = local;
        string? id = _saveTargetId;
        _saveTargetId = null;
        _saveTargetName = null;
        if (id is not null) await JavaScript.InvokeVoidAsync("artsReportFiles.release", id);
    }

    /// <summary>接收浏览器文件选择结果，不暴露任何本机完整路径。</summary>
    public sealed class SaveTarget
    {
        /// <summary>选择、取消或不支持状态。</summary>
        public string Status { get; set; } = string.Empty;
        /// <summary>仅在当前页面有效的句柄标识。</summary>
        public string? Id { get; set; }
        /// <summary>用户最终选定的文件名，用于选择模板序列化格式。</summary>
        public string? Name { get; set; }
    }

    /// <summary>显示原生辅助对话框，由浏览器管理键盘焦点、Esc 和关闭后的焦点归还。</summary>
    /// <param name="dialog">本设计器内已挂载的文件工具对话框。</param>
    /// <param name="message">可选的下载回退说明。</param>
    private async Task OpenFileDialogAsync(ElementReference dialog, string message = "")
    {
        State.ReportFileStatus(message);
        await JavaScript.InvokeVoidAsync("artsReportFiles.showDialog", dialog);
    }

    private void OnDocumentChanged()
    {
        // 文档或选择变化后让旧下载入口失效，避免误把之前的快照当作最新报表。
        _templateDownloadUrl = null;
        StateHasChanged();
    }

    /// <summary>替换整个文档前明确询问；取消不改动文档、选区与撤销历史。</summary>
    private async Task<bool> ConfirmReplaceAsync() => !State.HasUnsavedChanges ||
        await JavaScript.InvokeAsync<bool>("confirm", "当前报表有未保存修改。确定放弃这些修改并继续吗？");

    private async Task NewReportAsync()
    {
        if (!await ConfirmReplaceAsync()) return;
        State.NewBlankReport();
        await ResetSaveTargetAsync(local: false);
        _templateFileName = "report.artsreport.json";
        _templateContent = "";
        _showPreviewPanel = false;
        _templateDownloadUrl = null;
    }

    /// <summary>只合并本次选择的两个文件，不以模板提供的文件名请求浏览器文件权限。</summary>
    /// <param name="files">用户同时选中的父、子模板，选择顺序任意。</param>
    /// <returns>展开后的模板及新的建议文件名。</returns>
    private static async Task<(string Name, string Content)> ReadInheritedPairAsync(IReadOnlyList<IBrowserFile> files)
    {
        if (files.Any(item => !item.Name.EndsWith(".frx", StringComparison.OrdinalIgnoreCase) || item.Size > MaximumTemplateBytes)
            || files.Sum(item => item.Size) > MaximumTemplateBytes)
            throw new InvalidDataException("同时打开时请选择一对总计不超过 20 MiB 的 FRX 父子模板。");
        string[] texts = new string[2];
        for (int i = 0; i < files.Count; i++)
        {
            await using var stream = files[i].OpenReadStream(MaximumTemplateBytes);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            texts[i] = await reader.ReadToEndAsync();
        }
        using var first = XmlReader.Create(new StringReader(texts[0]), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        int child = first.MoveToContent() == XmlNodeType.Element && first.Name == "inherited" ? 0 : 1;
        string content = FrxInheritance.Expand(texts[child], files[1 - child].Name, texts[1 - child]);
        return (Path.GetFileNameWithoutExtension(files[child].Name) + ".expanded.frx", content);
    }

    /// <summary>按实际文件名判断格式并限制读取大小；读取或解析失败不覆盖已有报表。</summary>
    private async Task OpenLocalFileAsync(InputFileChangeEventArgs args)
    {
        if (_fileOperationBusy) return;
        try
        {
            if (args.FileCount > 2) throw new InvalidDataException("请选择一个模板，或同时选择一对 FRX 父子模板。");
            if (args.FileCount == 2)
            {
                if (_hostSavingEnabled) throw new InvalidDataException("宿主编辑会话仅接收单个模板，请在独立设计器中先将父子模板另存为独立副本。");
                if (!await ConfirmReplaceAsync()) return;
                _fileOperationBusy = true;
                var pair = await ReadInheritedPairAsync(args.GetMultipleFiles(2));
                await State.OpenTemplateAsync(pair.Content, pair.Name, _restoreNativeCellPadding);
                if (State.ErrorMessage is not null) { State.ReportFileStatus(State.ErrorMessage); return; }
                _templateFileName = pair.Name;
                _templateContent = pair.Content;
                State.MarkHostDraftUnsaved();
                await ResetSaveTargetAsync();
                _showPreviewPanel = false;
                State.ReportFileStatus("已合并所选父子模板。请另存为独立副本，后续不再自动跟随父模板。");
                return;
            }
            IBrowserFile file = args.File;
            bool word = !_hostSavingEnabled && file.Name.EndsWith(".docx", StringComparison.OrdinalIgnoreCase);
            if (word && file.Size > 16 * 1024 * 1024)
            {
                State.ReportFileStatus("Word 文档超过 16 MiB，未导入。");
                return;
            }
            if (!word && !IsTemplateFileName(file.Name))
            {
                State.ReportFileStatus("请选择 JSON、XML 或 FRX 模板。");
                return;
            }
            if (file.Size > MaximumTemplateBytes)
            {
                State.ReportFileStatus("模板超过 20 MB，请缩小模板或通过服务端加载。");
                return;
            }
            if (!await ConfirmReplaceAsync()) return;
            // 文件流读取会异步让出执行；期间禁止画布编辑，避免确认之后新增的改动被覆盖。
            _fileOperationBusy = true;
            await using Stream stream = file.OpenReadStream(MaximumTemplateBytes);
            string templateName = word ? Path.GetFileNameWithoutExtension(file.Name) + ".artsreport.json" : file.Name;
            string content;
            string status = $"已打开 {file.Name}。";
            if (word)
            {
                // Word 只作输入，按新的 JSON 草稿载入，不继承上次授权的文件句柄或原文档扩展名。
                using MemoryStream data = new((int)file.Size);
                await stream.CopyToAsync(data);
                var result = new DocxReportImporter().Import(data.GetBuffer().AsMemory(0, (int)data.Length));
                using MemoryStream json = new();
                var templates = new ReportTemplateService([new JsonReportTemplateSerializer()]);
                await templates.SaveAsync(json, templateName, result.Document);
                if (json.Length > MaximumTemplateBytes) throw new InvalidDataException("转换后的模板超过 20 MiB。");
                content = Encoding.UTF8.GetString(json.GetBuffer(), 0, (int)json.Length);
                status = $"已转为可编辑报表，共 {result.Document.Pages.Count} 页。请另存模板。" +
                    (result.Diagnostics.Count == 0 ? "" : $"有 {result.Diagnostics.Count} 项转换提示。{result.Diagnostics[0]}");
            }
            else
            {
                using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                content = await reader.ReadToEndAsync();
            }
            await State.OpenTemplateAsync(content, templateName, _restoreNativeCellPadding);
            if (State.ErrorMessage is not null)
            {
                State.ReportFileStatus(State.ErrorMessage);
                return;
            }
            _templateFileName = templateName;
            if (_hostSavingEnabled || word) State.MarkHostDraftUnsaved();
            await ResetSaveTargetAsync();
            _templateContent = content;
            _templateDownloadUrl = null;
            _showPreviewPanel = false;
            State.ReportFileStatus(status);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or JSException or InvalidDataException or ReportTemplateSerializationException or XmlException)
        {
            State.ReportFileStatus($"读取模板失败：{exception.Message}");
        }
        finally
        {
            _fileOperationBusy = false;
            // 读取流关闭后重建原生输入，同一文件在确认取消或外部修改后仍可再次选择。
            _openInputVersion++;
        }
    }

    /// <summary>按当前文件名生成下载副本，交给浏览器后保留主文档的保存状态。</summary>
    private async Task RequestTemplateDownloadAsync()
    {
        if (_hostSavingEnabled || State.IsBusy || _fileOperationBusy) return;
        _fileOperationBusy = true;
        try
        {
            await DownloadTemplateAsync();
            if (_templateDownloadUrl is null) return;
            await JavaScript.InvokeVoidAsync("artsReportFiles.download", _templateDownloadUrl, _downloadFileName);
            State.ReportFileStatus($"已请求下载 {_downloadFileName}。");
        }
        catch (JSException error)
        {
            State.ReportFileStatus($"下载失败：{error.Message}");
        }
        finally { _fileOperationBusy = false; }
    }

    /// <summary>生成独立下载快照，用户点击链接后由浏览器选择下载位置，不请求任意磁盘写权限。</summary>
    private async Task DownloadTemplateAsync()
    {
        _templateDownloadUrl = null;
        string fileName = Path.GetFileName(_templateFileName.Trim().Replace('\\', '/'));
        if (!IsTemplateFileName(fileName))
        {
            State.ReportFileStatus("文件名必须以 .json、.xml 或 .frx 结尾，例如 月度销售.artsreport.json。");
            return;
        }
        string content = await State.SaveTemplateAsync(fileName);
        if (State.ErrorMessage is not null)
        {
            State.ReportFileStatus(State.ErrorMessage);
            return;
        }
        _downloadFileName = fileName;
        _templateDownloadUrl = "data:application/octet-stream;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(content));
    }

    private static bool IsTemplateFileName(string name) =>
        new[] { ".json", ".xml", ".frx" }.Any(extension => name.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
}
