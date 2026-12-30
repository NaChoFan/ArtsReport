using System.Text;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>当模板仍保留原生高级矩阵时，提醒用户用模型格式另存高级配置，避免把产品专有选项写回原始节点。</summary>
    internal bool HasNativeAdvancedMatrix => _frxSource?.HasNativeAdvancedMatrix == true;

    /// <summary>仅在当前 FRX 的全部诊断均为受限列表求和时显示转换入口。点击后仍需独立核验原件及当前模型。</summary>
    internal bool HasAdvancedSumConversion => _frxSource is not null && ImportDiagnostics.Count > 0
        && ImportDiagnostics.All(item => item.Code == "FRX_ADVMATRIX_STATIC_SUM");

    /// <summary>显式转换只含纯列表求和的 FRX。先在副本上严格重读原件的转换结果和当前设计投影，成功后沿用现有文档及预览数据授权。</summary>
    /// <returns>成功得到可撤销、未保存的无脚本副本时为真，失败时保留原模型及兼容诊断。</returns>
    internal async Task<bool> ConvertAdvancedSumAsync()
    {
        if (IsBusy || !HasAdvancedSumConversion || _frxSource is not { } source) return false;
        try
        {
            IsBusy = true;
            NotifyChanged();
            var owner = Report;
            if (!source.TryPrepareStaticSum(owner, out var original, out string method) || original is null)
                throw new ReportTemplateSerializationException("原始脚本、函数调用或字段无法核对，或脚本已被修改。");
            var snapshot = ReportTemplateService.CaptureSnapshot(owner);
            await CheckStaticSumCopyAsync(original.ToString(SaveOptions.DisableFormatting)).ConfigureAwait(false);
            var formulas = original.Descendants("AdvMatrixObject").Elements("TableRow").Elements("TableCell")
                .Select(cell => (string?)cell.Attribute("Text")).OfType<string>().Where(text => text.StartsWith("[Sum(", StringComparison.Ordinal))
                .Distinct(StringComparer.Ordinal).ToDictionary(text => $"[{method}" + text[4..], StringComparer.Ordinal);
            await using var json = new MemoryStream(snapshot, writable: false);
            var model = await _templateService.LoadAsync(json, "draft.artsreport.json").ConfigureAwait(false);
            RemoveListSum(model, formulas);
            // 除明确的原型数值格外，另加的事件、文本或其他表达式仍指向该函数时，不能移除脚本。
            string updated = Encoding.UTF8.GetString(ReportTemplateService.CaptureSnapshot(model));
            if (updated.Contains(method, StringComparison.Ordinal))
                throw new ReportTemplateSerializationException("当前设计仍在其他位置引用该函数。");
            await using var frx = new MemoryStream();
            await _templateService.SaveAsync(frx, "converted.frx", model).ConfigureAwait(false);
            string projection = Encoding.UTF8.GetString(frx.ToArray()).TrimStart('\uFEFF');
            if (XElement.Parse(projection).DescendantsAndSelf().Attributes().Any(a => a.Name.LocalName.EndsWith("Event", StringComparison.Ordinal)))
                throw new ReportTemplateSerializationException("当前设计含有额外的事件绑定。");
            await CheckStaticSumCopyAsync(projection).ConfigureAwait(false);
            if (!ReferenceEquals(Report, owner) || _frxSource != source || !snapshot.AsSpan().SequenceEqual(ReportTemplateService.CaptureSnapshot(owner)))
                throw new ReportTemplateSerializationException("核验期间文档发生变化，请重新操作。");
            CaptureEditSnapshot();
            RemoveListSum(owner, formulas);
            _frxSource = null;
            ImportDiagnostics = [];
            IsScriptEditorOpen = false;
            FocusedScriptMethod = null;
            StatusMessage = "已将纯列表求和转换为内置 Sum，未执行脚本。请另存为新模板。";
            MarkChanged();
            return true;
        }
        catch (ReportTemplateSerializationException error)
        {
            SetError($"未转换高级矩阵，原件保留。{error.Message}");
            return false;
        }
        finally
        {
            IsBusy = false;
            NotifyChanged();
        }
    }

    /// <summary>用业务端的严格选项核对转换后文档，不允许跳过对象或保留脚本。</summary>
    /// <param name="text">待验证的 FRX 副本。</param>
    /// <returns>至少含一个实际可求和矩阵且无兼容诊断时完成。</returns>
    private async Task CheckStaticSumCopyAsync(string text)
    {
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
        var model = await _templateService.LoadAsync(stream, "verified.frx", new ReportLoadOptions { RejectUnsupportedContent = true }).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(model.ScriptCode)
            || !EnumerateComponents(model.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components))
                .OfType<MatrixObject>().Any(matrix => matrix.AggregateKind == MatrixAggregateKind.Sum && !string.IsNullOrWhiteSpace(matrix.ValueExpression)))
            throw new ReportTemplateSerializationException("副本必须含有可求和的矩阵，且不能包含脚本。");
    }

    /// <summary>保留原有的列、行、样式和编辑记录。只清理已经投影为内置聚合的原生明细及交叉总计公式。</summary>
    /// <param name="model">经原件核验的导入模型或独立预检副本。</param>
    /// <param name="formulas">严格检查过的完整原型公式及内置求和写法。不会对编辑后的任意函数前缀做替换。</param>
    private static void RemoveListSum(ReportDocument model, IReadOnlyDictionary<string, string> formulas)
    {
        model.ScriptCode = string.Empty;
        var components = EnumerateComponents(model.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components));
        foreach (var matrix in components.OfType<MatrixObject>())
        {
            if (matrix.AggregateKind != MatrixAggregateKind.Sum || matrix.Appearance is not { } style) continue;
            foreach (var cell in new[] { style.Detail.Detail, style.Detail.Total, style.Total?.Detail, style.Total?.Total })
            {
                if (cell is null) continue;
                if (formulas.TryGetValue(cell.Text.Trim(), out string? text)) cell.Text = text;
                if (cell.Expression is { } expression && formulas.TryGetValue(expression, out string? formula)) cell.Expression = formula;
            }
        }
    }
}
