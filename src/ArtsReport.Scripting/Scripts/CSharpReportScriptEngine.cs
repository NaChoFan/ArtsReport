using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.Scripting;
using ArtsReport.Core;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace ArtsReport.Scripting;

/// <summary>
/// 基于 Roslyn Scripting 的 C# 报表脚本执行引擎。
/// </summary>
public sealed class CSharpReportScriptEngine : IReportScriptEngine
{
    /// <summary>本次编译包含脚本能力。实际运行时另按动态代码支持选择进程内或独立宿主。</summary>
    internal static bool IsIncluded => true;

    /// <summary>直接在当前进程使用 Roslyn 时的动态编译能力诊断。</summary>
    internal const string DynamicScriptUnavailable = "当前运行时不支持在进程内动态编译 C#。Native AOT 应用可通过 Integration.Report 和随包部署的 ScriptHost 执行可信脚本。";

    /// <inheritdoc />
    public async Task<object?> ExecuteAsync(string script, ScriptExecutionOptions options, CancellationToken cancellationToken = default)
    {
        using CSharpReportScriptSession session = await CreateSessionAsync(script, options, cancellationToken).ConfigureAwait(false);
        return session.InitialReturnValue;
    }

    /// <summary>明确授权后创建独立会话，初始化仅执行一次，后续求值共享变量/方法，不反复运行初始化代码。</summary>
    /// <exception cref="PlatformNotSupportedException">宿主已授权脚本，但运行时不支持动态代码。</exception>
    public async Task<CSharpReportScriptSession> CreateSessionAsync(string script, ScriptExecutionOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options); ArgumentNullException.ThrowIfNull(script);
        cancellationToken.ThrowIfCancellationRequested();
        if (!options.AllowScriptExecution) throw new ReportScriptException("当前宿主未允许执行C#脚本。");
        if (options.Timeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(options), "脚本等待超时须大于0。");
        if (!RuntimeFeature.IsDynamicCodeSupported) throw new PlatformNotSupportedException(DynamicScriptUnavailable);
        return await CompileSessionAsync(script, options, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>将 Roslyn 编译和初始化放在单独的异步状态机内，供支持动态代码的已授权宿主调用。</summary>
    /// <param name="script">经宿主审核的完整脚本原文。</param>
    /// <param name="options">本次会话的程序集引用、执行上下文及等待时限。</param>
    /// <param name="cancellationToken">编译或等待初始化时的取消令牌。</param>
    /// <returns>已经执行初始化且绑定到当前脚本实例的会话。</returns>
    private static async Task<CSharpReportScriptSession> CompileSessionAsync(string script, ScriptExecutionOptions options, CancellationToken cancellationToken)
    {
        try
        {
            ScriptOptions scriptOptions = CreateScriptOptions(options);
            ReportScriptGlobals globals = new(options.ExecutionContext, options.ReportHost);
            (string code, string targetVariable) = CSharpReportScriptSource.AddInstanceAnchor(script);
            Script<object?> compiled = CSharpScript.Create<object?>(code, scriptOptions, globalsType: typeof(ReportScriptGlobals));
            if (options.RequiredEventHandlers.Count > 0)
            {
                var diagnostics = compiled.Compile(cancellationToken);
                if (diagnostics.Any(diagnostic => diagnostic.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error))
                    throw new CompilationErrorException("命名事件脚本编译失败。", diagnostics);
                ScriptEventSignature.ValidateCompilation(compiled.GetCompilation(), options.RequiredEventHandlers);
            }
            ScriptState<object?> state = await compiled.RunAsync(globals, cancellationToken: cancellationToken)
                .WaitAsync(options.Timeout, cancellationToken).ConfigureAwait(false);
            object target = ((Delegate)state.Variables.Single(variable => variable.Name == targetVariable).Value).Target
                ?? throw new ReportScriptException("脚本初始化未生成有效的实例锚点。");
            return new(state, scriptOptions, globals, options.Timeout, target);
        }
        catch (Exception error) { ExceptionDispatchInfo.Capture(CSharpReportScriptSession.NormalizeError(error)).Throw(); throw; }
    }

    private static ScriptOptions CreateScriptOptions(ScriptExecutionOptions options)
    {
        ScriptOptions scriptOptions = ScriptOptions.Default
            .WithImports(options.Imports)
            .WithReferences(typeof(object).Assembly, typeof(Enumerable).Assembly, typeof(ReportDocument).Assembly,
                typeof(ReportScriptGlobals).Assembly, typeof(Microsoft.CSharp.RuntimeBinder.Binder).Assembly);

        if (options.References.Count > 0)
        {
            scriptOptions = scriptOptions.AddReferences(options.References);
        }

        return scriptOptions;
    }
}
