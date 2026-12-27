using System.Runtime.CompilerServices;

// 由集成层在一次准备期间组合静态规则与内嵌位图校验，不对模板公开绑定入口。
[assembly: InternalsVisibleTo("ArtsReport.Integration")]
