using ArtsReport.Core;
using ArtsReport.Layout;
using System.Globalization;
using System.Text;

namespace ArtsReport.Compatibility.FastReport;

/// <summary>有界的产品条码模块快照，不按文字重新编码；与原生Barcode编码选项明确区分。</summary>
internal static class FpxBarcodeModules
{
    private const int MaximumModules = 1_000_000;

    /// <summary>固定单对象上限先于分配检查，避免大矩阵乘法溢出或Kind与维度相互矛盾。</summary>
    internal static void Validate(BarcodeKind kind, int matrixSize, int count)
    {
        if (!Enum.IsDefined(kind) || count > MaximumModules || matrixSize < 0)
            throw new InvalidDataException("条码模块类型、数量或矩阵尺寸超出快照范围。");
        bool isMatrix = BarcodeModuleMetrics.IsMatrixKind(kind);
        if (!isMatrix && matrixSize != 0 || isMatrix && (count != 0 || matrixSize != 0)
            && !BarcodeModuleMetrics.IsValidMatrix(kind, matrixSize, count))
            throw new InvalidDataException("条码模块数量与编码类型/矩阵尺寸不一致。");
    }

    /// <summary>显式保存最终位序，不规范化空格或校验位；取消检查贯穿较大的模块复制。</summary>
    internal static string Encode(BarcodeLayoutContent content, CancellationToken token)
    {
        Validate(content.Kind, content.MatrixSize, content.Modules.Count); token.ThrowIfCancellationRequested();
        _ = BarcodeModuleMetrics.GetTotalWidth(content);
        char[] bits = new char[content.Modules.Count];
        for (int index = 0; index < bits.Length; index++)
        {
            if ((index & 4095) == 0) token.ThrowIfCancellationRequested();
            bits[index] = content.Modules[index] ? '1' : '0';
        }
        return new(bits);
    }

    /// <summary>仅接受原始0/1，空白也不是合法模块；固定限额和维度先于目标列表分配。</summary>
    internal static List<bool> Decode(string bits, BarcodeKind kind, int matrixSize, CancellationToken token)
    {
        Validate(kind, matrixSize, bits.Length); token.ThrowIfCancellationRequested();
        List<bool> result = new(bits.Length);
        for (int index = 0; index < bits.Length; index++)
        {
            if ((index & 4095) == 0) token.ThrowIfCancellationRequested();
            if (bits[index] is not ('0' or '1')) throw new InvalidDataException("条码模块快照只能包含0/1。");
            result.Add(bits[index] == '1');
        }
        return result;
    }

    /// <summary>权重使用逐值R格式，不量化为等宽位；默认null不写扩展，以保持旧快照含义。</summary>
    internal static string? EncodeWidths(BarcodeLayoutContent content, CancellationToken token)
    {
        if (content.ModuleWidths is not { } widths) return null;
        _ = BarcodeModuleMetrics.GetTotalWidth(content);
        StringBuilder text = new();
        for (int index = 0; index < widths.Count; index++)
        {
            if ((index & 4095) == 0) token.ThrowIfCancellationRequested();
            if (index > 0) text.Append(','); text.Append(widths[index].ToString("R", CultureInfo.InvariantCulture));
        }
        return text.ToString();
    }

    /// <summary>按模块数量有界解析；不Split任意长输入产生第二份无界数组，空权重与未声明分离。</summary>
    internal static void DecodeWidths(string? text, BarcodeLayoutContent content, CancellationToken token)
    {
        if (text is null) return;
        if (content.MatrixSize != 0) throw new InvalidDataException("二维码不接受一维模块宽度。");
        List<double> widths = new(content.Modules.Count); int start = 0;
        while (start < text.Length)
        {
            token.ThrowIfCancellationRequested();
            if (widths.Count >= content.Modules.Count) throw new InvalidDataException("条码模块宽度数量不匹配。");
            int end = text.IndexOf(',', start); if (end < 0) end = text.Length;
            if (!double.TryParse(text.AsSpan(start, end - start), NumberStyles.Float, CultureInfo.InvariantCulture, out double width))
                throw new InvalidDataException("条码模块宽度无效。");
            widths.Add(width); start = end + 1;
        }
        if (text.EndsWith(',')) throw new InvalidDataException("条码模块宽度不能以分隔符结束。");
        content.ModuleWidths = widths; _ = BarcodeModuleMetrics.GetTotalWidth(content);
    }
}
