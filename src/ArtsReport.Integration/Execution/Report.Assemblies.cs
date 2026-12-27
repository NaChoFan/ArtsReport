using System.Reflection;
using ArtsReport.Scripting;
using ArtsReport.Scripting.Scripts;

namespace ArtsReport.Integration;

public partial class Report
{
    /// <summary>获取附加脚本引用的副本，或整体替换声明；保存在模板中，不包含Roslyn的隐式基础引用。设置不加载代码。</summary>
    public string[] ReferencedAssemblies
    {
        get { ThrowIfDisposed(); return Document.ReferencedAssemblies.ToArray(); }
        set
        {
            ThrowIfDisposed(); ArgumentNullException.ThrowIfNull(value);
            string[] names = ValidateAssemblyNames(value);
            Document.ReferencedAssemblies = names.ToList();
        }
    }

    /// <summary>追加一个附加程序集名称或路径，保留顺序/重复；仅在宿主明确执行可信脚本时解析，不在注册时加载。</summary>
    public void AddReferencedAssembly(string assemblyName) => AddReferencedAssembly(new[] { assemblyName });

    /// <summary>批量追加脚本引用；先校验全部输入，失败不修改声明。支持简单名称、完整名称及绝对/应用目录相对DLL路径。</summary>
    public void AddReferencedAssembly(IList<string> assemblyNames)
    {
        ThrowIfDisposed(); ArgumentNullException.ThrowIfNull(assemblyNames);
        string[] names = ValidateAssemblyNames(assemblyNames);
        Document.ReferencedAssemblies.AddRange(names);
    }

    private static string[] ValidateAssemblyNames(IEnumerable<string> names)
    {
        string[] snapshot = names.ToArray();
        foreach (string name in snapshot)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            if (name.IndexOfAny(['\r', '\n', '\0']) >= 0)
                throw new ArgumentException("程序集声明不能包含换行或空字符。", nameof(names));
        }
        return snapshot;
    }

    private IReadOnlyList<Assembly> ResolveScriptReferences(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // 显式Assembly与名称引用最终都汇入既有Roslyn选项；模板中的声明本身不授予代码执行权限。
        List<Assembly> references = new(_assemblies);
        foreach (string declaration in ValidateAssemblyNames(Document.ReferencedAssemblies))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                Assembly reference = ScriptAssemblyResolver.Resolve(declaration.Trim());
                if (!references.Contains(reference)) references.Add(reference);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or BadImageFormatException or ArgumentException)
            {
                // 不将宿主路径写进对外消息；内部异常仍保留具体装载诊断供可信日志定位。
                throw new ReportScriptException("无法解析报表脚本的附加程序集引用。", error);
            }
        }
        return references;
    }

}
