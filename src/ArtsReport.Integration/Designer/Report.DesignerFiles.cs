using ArtsReport.Core;

namespace ArtsReport.Integration;

public partial class Report
{
    private string? _templateFilePath;
    // null 保持普通产品保存策略。兼容设计器区分首次独占创建和后续带备份替换。
    private bool? _createDesignerFile;

    /// <summary>当前模板的绝对文件路径。文件加载/保存后自动记录；正文或流加载后为空。可由可信宿主显式指定设计器保存目标。</summary>
    public string? FileName
    {
        get { ThrowIfDisposed(); return _templateFilePath; }
        set
        {
            ThrowIfDisposed();
            string? target = string.IsNullOrWhiteSpace(value) ? null : Path.GetFullPath(value);
            if (_createDesignerFile.HasValue && _templateFilePath != target)
                _createDesignerFile = target is null ? null : true;
            _templateFilePath = target;
        }
    }

    /// <summary>只为兼容设计会话启用文件保护。本方法不创建文件，显式保存时才检查目标。</summary>
    /// <param name="isNew">新模板首次保存必须独占创建。已有模板及后续保存须原子备份旧版。</param>
    /// <exception cref="InvalidOperationException">宿主尚未指定可信的模板保存路径。</exception>
    internal void ProtectDesignerFile(bool isNew)
    {
        ThrowIfDisposed();
        if (_templateFilePath is null) throw new InvalidOperationException("请先指定设计模板文件名。");
        _createDesignerFile = isNew;
    }

    /// <summary>产品设计器的唯一保存入口：先验证并原子写入文件，成功后才提交模型和保存点。新模板放在程序目录ReportTemp，后续保存使用同一文件。</summary>
    /// <param name="content">当前设计器实例提交的 JSON 草稿，不包含临时预览数据。</param>
    /// <param name="token">写入正式文件前可取消，提交后不再回滚。</param>
    /// <returns>实际完成保存的绝对路径。</returns>
    internal async Task<string> SaveDesignerContentAsync(string content, CancellationToken token)
    {
        ThrowIfDisposed(); token.ThrowIfCancellationRequested(); EnsurePreparationIdle();
        ReportDocument? owner = _document;
        bool? create = _createDesignerFile;
        string target = _templateFilePath ?? Path.Combine(AppContext.BaseDirectory, "ReportTemp", $"Report-{Guid.NewGuid():N}.artsreport.json");
        using Report candidate = new();
        await candidate.LoadContentAsync(content, "report.artsreport.json", token).ConfigureAwait(false);
        var transition = PlanGraphLoad(candidate.Document);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        if (create.HasValue)
        {
            // 文件内容须能以实际目标格式严格重读；失败不能生成备份或改动原件。
            using MemoryStream buffer = new();
            string fileName = Path.GetFileName(target);
            await candidate.SaveAsync(buffer, fileName, token).ConfigureAwait(false);
            buffer.Position = 0;
            using Report reopened = new();
            await reopened.LoadAsync(buffer, fileName, token).ConfigureAwait(false);
            ValidateDesignerBindings(owner, candidate.Document, reopened.Document);
            await WriteFileAtomicallyAsync(target, buffer.ToArray(), token, (temporary, destination) =>
            {
                lock (_preparationGate)
                {
                    ThrowIfDisposed();
                    token.ThrowIfCancellationRequested();
                    if (!ReferenceEquals(owner, _document) || _templateFilePath != destination || _createDesignerFile != create)
                        throw new InvalidOperationException("设计模板或保存目标已变更，请重新打开设计器。");
                    // 不做存在性预判，避免检查后由另一会话创建的同名文件被覆盖。
                    if (create.Value) File.Move(temporary, destination);
                    else File.Replace(temporary, destination, $"{destination}.{Guid.NewGuid():N}.bak");
                    _createDesignerFile = false;
                }
            }).ConfigureAwait(false);
        }
        else
        {
            await candidate.SaveAsync(target, token).ConfigureAwait(false);
        }
        // 文件替换成功以后不再因迟到取消把一次真实保存误报成未保存。
        CommitDocument(candidate.Document, transition);
        _templateFilePath = target;
        return target;
    }

    /// <summary>保证宿主已绑定的内部源名和注册域未被设计草稿移除，并检查目标格式保留这些表与列。</summary>
    /// <param name="owner">本次设计会话的原文档，未加载时没有宿主表。</param>
    /// <param name="draft">经校验的设计草稿，允许有意调整列和启用状态。</param>
    /// <param name="reopened">严格读取待写字节得到的文档。</param>
    /// <exception cref="InvalidDataException">源名、注册身份或草稿字段在往返中丢失。</exception>
    private void ValidateDesignerBindings(ReportDocument? owner, ReportDocument draft, ReportDocument reopened)
    {
        if (owner is null) return;
        foreach (ReportDataSource source in owner.DataSources.Where(item => _data.ObjectSources.ContainsKey(item.Name)))
        {
            ReportDataSource? edited = draft.FindDataSource(source.Name);
            ReportDataSource? saved = reopened.FindDataSource(source.Name);
            if (edited is null || saved is null || source.ReferenceName != edited.ReferenceName ||
                saved.ReferenceName != edited.ReferenceName || saved.Enabled != edited.Enabled ||
                !edited.Fields.Select(field => field.Name).SequenceEqual(saved.Fields.Select(field => field.Name)))
                throw new InvalidDataException($"保存会丢失数据源 {source.Name} 的注册信息或字段，已保留原模板。");
        }
    }
}
