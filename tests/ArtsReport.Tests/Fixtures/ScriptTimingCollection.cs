namespace ArtsReport.Tests.Fixtures;

/// <summary>
/// 将等待真实 Roslyn 提交和异步续体的用例与并发编译隔离，避免测试调度占满脚本等待时间。
/// 保留每个用例原有的超时、取消、并发调用及状态断言。
/// </summary>
[CollectionDefinition(nameof(ScriptTimingCollection), DisableParallelization = true)]
public sealed class ScriptTimingCollection
{
}
