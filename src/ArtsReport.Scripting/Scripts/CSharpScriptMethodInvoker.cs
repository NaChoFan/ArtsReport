using System.Globalization;
using System.Reflection;

namespace ArtsReport.Scripting;

// 方法绑定与脚本编译分离：真实CLR参数不经过文字转换；目标仍是当前Roslyn初始化实例。
internal static class CSharpScriptMethodInvoker
{
    internal static object? Invoke(object target, string name, object?[]? arguments)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.InvokeMethod | BindingFlags.OptionalParamBinding;
        object?[] values = arguments?.ToArray() ?? [];
        MethodBase[] candidates = target.GetType().GetMethods(flags)
            .Where(method => method.Name == name && AcceptsNullArguments(method, values)).Cast<MethodBase>().ToArray();
        if (candidates.Length == 0) throw new MissingMethodException("脚本没有匹配的方法签名。");
        MethodBase selected = Bind(flags, candidates, ref values, out object? state)
            ?? throw new MissingMethodException("脚本没有匹配的方法签名。");
        ParameterInfo[] parameters = selected.GetParameters();
        try { return selected.Invoke(target, BindingFlags.Default, Type.DefaultBinder, values, CultureInfo.InvariantCulture); }
        finally
        {
            if (state is not null) Type.DefaultBinder.ReorderArgumentArray(ref values, state);
            // 只回传ref/out：可选参数补值及params数组打包不应改写调用方普通参数数组。
            if (arguments is not null)
                for (int index = 0; index < Math.Min(arguments.Length, Math.Min(parameters.Length, values.Length)); index++)
                    if (parameters[index].ParameterType.IsByRef) arguments[index] = values[index];
        }
    }

    internal static void ValidateEventHandler(object target, string name)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        MethodInfo? method = target.GetType().GetMethod(name, flags, null, [typeof(object), typeof(EventArgs)], null);
        ScriptEventSignature.Validate(method?.ReturnType == typeof(void),
            method?.GetCustomAttribute<System.Runtime.CompilerServices.AsyncStateMachineAttribute>() is not null,
            method?.ContainsGenericParameters == true, method is not null);
    }

    private static MethodBase? Bind(BindingFlags flags, MethodBase[] candidates, ref object?[] values, out object? state)
    {
        try { return Type.DefaultBinder.BindToMethod(flags, candidates, ref values, null, CultureInfo.InvariantCulture, null, out state); }
        catch (MissingMethodException) when (candidates.Length == 1)
        {
            // CLR在“省略可选前缀+空params”时要求Missing占位；只补单一签名，不猜测多个重载的默认值。
            // 这仍是调用前的绑定阶段，尚未执行用户方法，不能用执行失败后的重试补偿副作用。
            ParameterInfo[] parameters = candidates[0].GetParameters();
            int prefix = parameters.Length;
            if (prefix > 0 && parameters[^1].GetCustomAttribute<ParamArrayAttribute>() is not null) prefix--;
            if (values.Length >= prefix || parameters.Skip(values.Length).Take(prefix - values.Length).Any(parameter => !parameter.IsOptional)) throw;
            object?[] padded = new object?[prefix]; Array.Copy(values, padded, values.Length);
            for (int index = values.Length; index < prefix; index++) padded[index] = Type.Missing;
            values = padded;
            return Type.DefaultBinder.BindToMethod(flags, candidates, ref values, null, CultureInfo.InvariantCulture, null, out state);
        }
    }

    private static bool AcceptsNullArguments(MethodInfo method, object?[] values)
    {
        ParameterInfo[] parameters = method.GetParameters();
        for (int index = 0; index < values.Length && index < parameters.Length; index++)
        {
            if (values[index] is not null || parameters[index].IsOut) continue;
            Type parameterType = parameters[index].ParameterType;
            if (parameterType.IsByRef) parameterType = parameterType.GetElementType()!;
            // DefaultBinder会把null也看成int等的候选，导致与string重载歧义甚至静默按0调用；业务输入不做这种降级。
            if (parameterType.IsValueType && Nullable.GetUnderlyingType(parameterType) is null) return false;
        }
        return true;
    }
}
