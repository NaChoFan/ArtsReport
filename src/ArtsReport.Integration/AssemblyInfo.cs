using System.Runtime.CompilerServices;

// 仅框架产品窗口共享无副作用设计草稿入口，不向业务方暴露UI内部管线。
[assembly: InternalsVisibleTo("ArtsReport.WinForms")]
[assembly: InternalsVisibleTo("ArtsReport.Wpf")]
[assembly: InternalsVisibleTo("ArtsReport.Avalonia")]
[assembly: InternalsVisibleTo("ArtsReport.WinForms.ProductTests")]

[assembly: InternalsVisibleTo("ArtsReport.Desktop.ProductTests")]
// 子进程与集成层使用同一份私有协议，业务项目无需引用宿主。
[assembly: InternalsVisibleTo("ArtsReport.ScriptHost")]
[assembly: InternalsVisibleTo("ArtsReport.Tests")]
[assembly: InternalsVisibleTo("ArtsReport.AspNetCore")]
