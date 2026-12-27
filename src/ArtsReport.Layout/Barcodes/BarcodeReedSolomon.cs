namespace ArtsReport.Layout.Barcodes;

/// <summary>每个符号独享的 Reed-Solomon 纠错器，QR 和 Data Matrix 共用块求余流程，分别指定有限域和起始根。</summary>
internal sealed class BarcodeReedSolomon
{
    private readonly int _polynomial;
    private readonly byte[] _generator;

    /// <summary>按码制构造本符号所有块共享的生成多项式，省略固定为一的最高次项。</summary>
    /// <param name="degree">每个分块的纠错码字数量。</param>
    /// <param name="polynomial">QR 取 0x11D，ECC 200 取 0x12D。</param>
    /// <param name="firstRoot">生成元首个根，QR 取 1，ECC 200 取 2。</param>
    internal BarcodeReedSolomon(int degree, int polynomial, byte firstRoot)
    {
        _polynomial = polynomial;
        byte[] coefficients = [1];
        byte root = firstRoot;
        for (int i = 0; i < degree; i++)
        {
            byte[] next = new byte[coefficients.Length + 1];
            for (int j = 0; j < coefficients.Length; j++)
            {
                next[j] ^= coefficients[j];
                next[j + 1] ^= GaloisMultiply(coefficients[j], root);
            }
            coefficients = next;
            root = GaloisMultiply(root, 2);
        }
        _generator = coefficients[1..];
    }

    /// <summary>计算独立块的 Reed-Solomon 余式，不修改原数据。</summary>
    /// <param name="data">单个完整数据块。</param>
    /// <returns>本块纠错码字。</returns>
    internal byte[] Remainder(byte[] data)
    {
        int degree = _generator.Length;
        byte[] result = new byte[degree];

        foreach (byte value in data)
        {
            byte factor = (byte)(value ^ result[0]);
            Array.Copy(result, 1, result, 0, degree - 1);
            result[^1] = 0;

            for (int index = 0; index < degree; index++)
            {
                result[index] ^= GaloisMultiply(_generator[index], factor);
            }
        }

        return result;
    }

    /// <summary>按当前码制的本原多项式做有限域乘法。</summary>
    /// <param name="left">左侧系数。</param>
    /// <param name="right">右侧系数。</param>
    /// <returns>约减后的单字节乘积。</returns>
    private byte GaloisMultiply(byte left, byte right)
    {
        int result = 0;
        int currentLeft = left;
        int currentRight = right;

        while (currentRight != 0)
        {
            if ((currentRight & 1) != 0)
            {
                result ^= currentLeft;
            }

            currentLeft <<= 1;

            if ((currentLeft & 0x100) != 0)
            {
                currentLeft ^= _polynomial;
            }

            currentRight >>= 1;
        }

        return (byte)result;
    }
}
