using Microsoft.CodeAnalysis;

namespace ArtsReport.Scripting;

// 编译前和运行分派前共用同一签名策略，分别从Roslyn符号/CLR元数据取得特征，不复制执行路径。
internal static class ScriptEventSignature
{
    internal static void Validate(bool returnsVoid, bool isAsync, bool isGeneric, bool parametersMatch)
    {
        if (!returnsVoid || isAsync || isGeneric || !parametersMatch)
            throw new ReportScriptException("命名报表事件必须是同步void方法，且参数为(object, EventArgs)，不能用async void或Task延长事件生命周期。");
    }

    internal static void ValidateCompilation(Compilation compilation, IEnumerable<string> names)
    {
        INamedTypeSymbol? eventArgs = compilation.GetTypeByMetadataName("System.EventArgs");
        foreach (string name in names.Distinct(StringComparer.Ordinal))
        {
            CSharpReportScriptSession.ValidateMethodName(name);
            IMethodSymbol? method = compilation.ScriptClass?.GetMembers(name).OfType<IMethodSymbol>().FirstOrDefault(candidate =>
                candidate.Parameters.Length == 2 && candidate.Parameters.All(parameter => parameter.RefKind == RefKind.None) &&
                candidate.Parameters[0].Type.SpecialType == SpecialType.System_Object && SymbolEqualityComparer.Default.Equals(candidate.Parameters[1].Type, eventArgs));
            Validate(method?.ReturnsVoid == true, method?.IsAsync == true, method?.IsGenericMethod == true, method is not null);
        }
    }
}
