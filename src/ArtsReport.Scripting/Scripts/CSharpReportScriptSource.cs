using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ArtsReport.Scripting;

// 在固定的脚本根中取得本实例，不反射Roslyn私有字段；模板原文不回写，调用仍共用初始化提交。
internal static class CSharpReportScriptSource
{
    internal static (string Code, string TargetVariable) AddInstanceAnchor(string script)
    {
        string suffix = Guid.NewGuid().ToString("N");
        string method = "__ArtsReportAnchor" + suffix, variable = "__ArtsReportTarget" + suffix;
        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(script, CSharpReportExpression.ParseOptions).GetCompilationUnitRoot();
        root = NativeReportScriptAdapter.Normalize(root);
        var helpers = CSharpSyntaxTree.ParseText($"void {method}() {{ global::System.GC.KeepAlive(Context); }}\nglobal::System.Action {variable} = {method};\n", CSharpReportExpression.ParseOptions)
            .GetCompilationUnitRoot().Members;
        SyntaxList<MemberDeclarationSyntax> members = root.Members;
        if (root.Usings.Count == 0 && members.Count > 0)
        {
            // #r/#load等开头指令仍放在第一段代码之前，不能因插入锚点变为后置指令。
            helpers = helpers.Replace(helpers[0], helpers[0].WithLeadingTrivia(members[0].GetLeadingTrivia()));
            members = members.Replace(members[0], members[0].WithoutLeadingTrivia());
        }
        return (root.WithMembers(members.InsertRange(0, helpers)).ToFullString(), variable);
    }
}
