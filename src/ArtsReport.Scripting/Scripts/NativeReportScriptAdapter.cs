#if !ARTSREPORT_NO_SCRIPTS
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
#endif

namespace ArtsReport.Scripting;

/// <summary>统一设计器与脚本引擎支持的报表类声明，隔离旧 FRX 的命名空间及导入提示。</summary>
internal static class NativeReportScriptAdapter
{
    internal const string ProductNamespace = "ArtsReport";
    internal const string ScriptNamespace = ProductNamespace + ".Scripts";
    internal const string ScriptClass = "ReportScript";
    private const string LegacyNamespace = "FastReport";

#if !ARTSREPORT_NO_SCRIPTS
    private static readonly HashSet<string> LegacyImports = new(StringComparer.Ordinal)
    {
        LegacyNamespace, "FastReport.Data", "FastReport.Dialog", "FastReport.Barcode", "FastReport.Table", "FastReport.Utils",
        "System.Windows.Forms", "System.Drawing",
    };

#endif
    /// <summary>预览与执行均按完整名称区分大小写，避免误把同名业务类当作报表脚本。</summary>
    /// <param name="name">去除记号间空白与注释后的完整命名空间。</param>
    /// <returns>仅接受设计器生成的命名空间与旧版 FRX 声明。</returns>
    internal static bool IsReportNamespace(string name) => name is ScriptNamespace or LegacyNamespace;

#if !ARTSREPORT_NO_SCRIPTS
    /// <summary>只在编译副本中展开报表类，保留模板原文与顶层脚本。</summary>
    /// <param name="root">待编译的 C# 脚本语法树根节点。</param>
    /// <returns>供 Roslyn 脚本会话使用的导入指令和类成员，非报表声明原样返回。</returns>
    /// <exception cref="ReportScriptException">报表声明含有不能展开的类结构。</exception>
    internal static CompilationUnitSyntax Normalize(CompilationUnitSyntax root)
    {
        if (root.Members.Count != 1 || root.Members[0] is not BaseNamespaceDeclarationSyntax space) return root;
        string name = string.Concat(space.Name.DescendantTokens().Select(token => token.Text));
        if (!IsReportNamespace(name)) return root;
        if (space.Members.Count != 1 || space.Members[0] is not ClassDeclarationSyntax { Identifier.ValueText: ScriptClass } script ||
            script.BaseList is not null || script.TypeParameterList is not null || script.ParameterList is not null || script.AttributeLists.Count != 0 ||
            script.Modifiers.Any(modifier => !modifier.IsKind(SyntaxKind.PublicKeyword) && !modifier.IsKind(SyntaxKind.PartialKeyword)) ||
            script.Members.Any(member => member is not FieldDeclarationSyntax and not MethodDeclarationSyntax and not PropertyDeclarationSyntax))
            throw new ReportScriptException("原生ReportScript仅支持无继承/构造器/类属性的普通字段、属性和方法；不支持的结构不能静默展开。");

        // 仅旧 FRX 的普通 using 可作为兼容提示忽略。新脚本、别名和静态导入均交给编译器校验。
        IEnumerable<UsingDirectiveSyntax> imports = root.Usings.Concat(space.Usings);
        if (name == LegacyNamespace)
            imports = imports.Where(item => item.Alias is not null || !item.StaticKeyword.IsKind(SyntaxKind.None)
                || item.Name is null || !LegacyImports.Contains(item.Name.ToString()));
        return root.WithUsings(SyntaxFactory.List(imports)).WithMembers(script.Members);
    }
#endif
}
