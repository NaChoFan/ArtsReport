namespace ArtsReport.Desktop.Runtime.Designer;

/// <summary>原生窗口收到关闭请求时，用户对当前未保存设计的处理方式。</summary>
internal enum CloseChoice
{
    /// <summary>保存成功后关闭窗口。</summary>
    Save,

    /// <summary>放弃尚未提交的编辑并关闭窗口。</summary>
    Discard,

    /// <summary>保留当前会话继续编辑。</summary>
    Cancel,
}
