namespace ArtsReport.Core;

/// <summary>位图纹理在一块图像以外的重复方式。</summary>
public enum TextureWrapMode
{
    /// <summary>按原方向平铺。</summary>
    Tile,
    /// <summary>奇数列水平翻转。</summary>
    TileFlipX,
    /// <summary>奇数行垂直翻转。</summary>
    TileFlipY,
    /// <summary>奇数行和奇数列分别翻转。</summary>
    TileFlipXY,
    /// <summary>单图裁切，不平铺。</summary>
    Clamp
}
