using System.Text;
using XmlCodecGenerator.Generation;

if (args.Length is < 1 or > 2 || args.Length == 2 && args[1] != "--check") throw new ArgumentException("请指定生成的C#文件路径，可追加--check仅校验。");
var generator = new CodecGenerator();
string code = generator.Generate();
string output = Path.GetFullPath(args[0]);
Directory.CreateDirectory(Path.GetDirectoryName(output)!);
if (args.Length == 2)
{
    if (!File.Exists(output) || File.ReadAllText(output).Replace("\r\n", "\n") != code.Replace("\r\n", "\n"))
        throw new InvalidOperationException("静态XML编解码与当前模型不一致，请重新生成并运行互读回归。");
    Console.WriteLine("静态XML编解码与当前模型一致。");
    return;
}
File.WriteAllText(output, code, new UTF8Encoding(false));
Console.WriteLine($"已生成静态XML编解码：{generator.Types.Count}个模型类型，{output}");
