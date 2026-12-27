using ArtsReport.Web.Protocol;

namespace ArtsReport.Web.Designer;

/// <summary>仅由当前宿主维护的临时设计状态，打开时绑定保存委托与数据源名。</summary>
internal sealed class DesignSession
{
    /// <summary>串行化同一模板窗口的保存与重载。</summary>
    internal readonly SemaphoreSlim Gate = new(1);
    /// <summary>最近一次已确认的设计模型和预览数据。</summary>
    internal readonly EngineOutput Snapshot;
    /// <summary>原始数据集注册域。</summary>
    internal readonly string Name;
    /// <summary>仅保留表名供保存时恢复原生字典。</summary>
    internal readonly string[] Tables;
    /// <summary>宿主指定的模板提交目标，不允许浏览器更换。</summary>
    internal readonly Func<string, string, string, string> Save;

    /// <summary>会话不保留 DataSet 和初始业务行对象。</summary>
    internal DesignSession(EngineInput input, EngineOutput snapshot, Func<string, string, string, string> save)
    {
        Snapshot = snapshot;
        Name = input.Name;
        Tables = input.Tables.Keys.ToArray();
        Save = save;
    }
}
