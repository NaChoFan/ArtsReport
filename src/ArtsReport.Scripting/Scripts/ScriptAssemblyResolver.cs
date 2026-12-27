using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace ArtsReport.Scripting.Scripts;

/// <summary>为已经获得宿主授权的 C# 脚本解析引用，模板读写和内置表达式均不触发程序集装载。</summary>
internal static class ScriptAssemblyResolver
{
    /// <summary>按原有宿主路径和默认装载上下文查找脚本依赖，动态加载只适用于未裁剪的常规宿主。</summary>
    /// <param name="declaration">已校验并去除首尾空白的名称或 DLL 路径。</param>
    /// <returns>装载到默认上下文的程序集。</returns>
    /// <exception cref="PlatformNotSupportedException">运行时无法动态执行代码。</exception>
    internal static Assembly Resolve(string declaration)
    {
        if (!RuntimeFeature.IsDynamicCodeSupported)
            throw new PlatformNotSupportedException(CSharpReportScriptEngine.DynamicScriptUnavailable);
        if (Path.IsPathRooted(declaration) || declaration.Contains(Path.DirectorySeparatorChar) || declaration.Contains(Path.AltDirectorySeparatorChar))
            return AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(declaration, AppContext.BaseDirectory));

        // DLL短名优先交给正常依赖解析；自定义文件仅在宿主应用目录查找，不猜模板目录或当前工作目录。
        string simpleName = declaration.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? declaration[..^4] : declaration;
        try { return AssemblyLoadContext.Default.LoadFromAssemblyName(new AssemblyName(simpleName)); }
        catch (FileNotFoundException) when (declaration.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            return AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, declaration));
        }
    }
}
