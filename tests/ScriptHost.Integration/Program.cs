using System.Runtime.CompilerServices;
using ScriptHost.Integration.Checks;

// 与发行版一样从实际发布目录调用，运行模式必须与当前二进制一致。
if (args.Length != 1 || args[0] is not ("static" or "jit" or "aot"))
    throw new ArgumentException("请指定 static、jit 或 aot。");
if (args[0] == "static") await ScriptModeChecks.VerifyStaticAsync();
else
{
    if (RuntimeFeature.IsDynamicCodeSupported != (args[0] == "jit"))
        throw new InvalidOperationException("实际动态代码能力与测试模式不符。");
    await ScriptModeChecks.VerifyScriptsAsync();
}
Console.WriteLine($"脚本模式 {args[0]} 验证通过，业务进程 {Environment.ProcessId}。");
