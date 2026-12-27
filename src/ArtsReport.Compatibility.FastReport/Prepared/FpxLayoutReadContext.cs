namespace ArtsReport.Compatibility.FastReport;

/// <summary>一次准备布局恢复的资源及合作取消上下文；原生文字展开预算不与静态字段或其他Report共享。</summary>
internal sealed class FpxLayoutReadContext(FpxPictureResources pictures, CancellationToken cancellationToken)
{
    private long _nativeBarcodeModules;

    internal FpxPictureResources Pictures { get; } = pictures;
    internal CancellationToken CancellationToken { get; } = cancellationToken;

    /// <summary>原生文字扩成模块前预留最坏计数，防止许多短XML对象合计分配数GB权重/位序。</summary>
    internal void ReserveNativeBarcodeModules(long maximumExpansion, FpxPreparedXmlNode node)
    {
        CancellationToken.ThrowIfCancellationRequested();
        if (maximumExpansion < 0 || maximumExpansion > 1_000_000 - _nativeBarcodeModules)
            throw FpxDiagnostics.At("FPX原生条码累计模块展开超过恢复上限", node);
        _nativeBarcodeModules += maximumExpansion;
    }
}
