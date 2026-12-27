namespace ArtsReport.Core;

/// <summary>指定 ECC 200 符号的行数和列数，边框包含在尺寸内，外部静区不计入。</summary>
public enum DataMatrixSymbolSize
{
    /// <summary>按容量自动选择最小方形码，保留旧模板默认行为。</summary>
    Auto = 0,

    /// <summary>按容量自动选择最小传统矩形码，最大 49 个数据码字。</summary>
    Rectangular = 1,

    /// <summary>固定 8 行、18 列，数据超出容量时停止编码并给出诊断。</summary>
    Size8x18 = 2,

    /// <summary>固定 8 行、32 列，数据超出容量时停止编码并给出诊断。</summary>
    Size8x32 = 3,

    /// <summary>固定 12 行、26 列，数据超出容量时停止编码并给出诊断。</summary>
    Size12x26 = 4,

    /// <summary>固定 12 行、36 列，数据超出容量时停止编码并给出诊断。</summary>
    Size12x36 = 5,

    /// <summary>固定 16 行、36 列，数据超出容量时停止编码并给出诊断。</summary>
    Size16x36 = 6,

    /// <summary>固定 16 行、48 列，数据超出容量时停止编码并给出诊断。</summary>
    Size16x48 = 7,

    /// <summary>固定 10 行、10 列，数据超出容量时停止编码并给出诊断。</summary>
    Size10x10 = 8,

    /// <summary>固定 12 行、12 列，数据超出容量时停止编码并给出诊断。</summary>
    Size12x12 = 9,

    /// <summary>固定 14 行、14 列，数据超出容量时停止编码并给出诊断。</summary>
    Size14x14 = 10,

    /// <summary>固定 16 行、16 列，数据超出容量时停止编码并给出诊断。</summary>
    Size16x16 = 11,

    /// <summary>固定 18 行、18 列，数据超出容量时停止编码并给出诊断。</summary>
    Size18x18 = 12,

    /// <summary>固定 20 行、20 列，数据超出容量时停止编码并给出诊断。</summary>
    Size20x20 = 13,

    /// <summary>固定 22 行、22 列，数据超出容量时停止编码并给出诊断。</summary>
    Size22x22 = 14,

    /// <summary>固定 24 行、24 列，数据超出容量时停止编码并给出诊断。</summary>
    Size24x24 = 15,

    /// <summary>固定 26 行、26 列，数据超出容量时停止编码并给出诊断。</summary>
    Size26x26 = 16,

    /// <summary>固定 32 行、32 列，数据超出容量时停止编码并给出诊断。</summary>
    Size32x32 = 17,

    /// <summary>固定 36 行、36 列，数据超出容量时停止编码并给出诊断。</summary>
    Size36x36 = 18,

    /// <summary>固定 40 行、40 列，数据超出容量时停止编码并给出诊断。</summary>
    Size40x40 = 19,

    /// <summary>固定 44 行、44 列，数据超出容量时停止编码并给出诊断。</summary>
    Size44x44 = 20,

    /// <summary>固定 48 行、48 列，数据超出容量时停止编码并给出诊断。</summary>
    Size48x48 = 21,

    /// <summary>固定 52 行、52 列，数据超出容量时停止编码并给出诊断。</summary>
    Size52x52 = 22,

    /// <summary>固定 64 行、64 列，数据超出容量时停止编码并给出诊断。</summary>
    Size64x64 = 23,

    /// <summary>固定 72 行、72 列，数据超出容量时停止编码并给出诊断。</summary>
    Size72x72 = 24,

    /// <summary>固定 80 行、80 列，数据超出容量时停止编码并给出诊断。</summary>
    Size80x80 = 25,

    /// <summary>固定 88 行、88 列，数据超出容量时停止编码并给出诊断。</summary>
    Size88x88 = 26,

    /// <summary>固定 96 行、96 列，数据超出容量时停止编码并给出诊断。</summary>
    Size96x96 = 27,

    /// <summary>固定 104 行、104 列，数据超出容量时停止编码并给出诊断。</summary>
    Size104x104 = 28,

    /// <summary>固定 120 行、120 列，数据超出容量时停止编码并给出诊断。</summary>
    Size120x120 = 29,

    /// <summary>固定 132 行、132 列，数据超出容量时停止编码并给出诊断。</summary>
    Size132x132 = 30,

    /// <summary>固定 144 行、144 列，数据超出容量时停止编码并给出诊断。</summary>
    Size144x144 = 31,
}
