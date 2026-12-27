using System.Runtime.CompilerServices;

// 仅给已有下游兼容层复用受限解码器；不为内部传输机制增加重复公开API。
[assembly: InternalsVisibleTo("ArtsReport.Compatibility.FastReport")]
// 撤销使用与模板保存相同的参数校验和 JSON 元数据，不公开内部快照格式。
[assembly: InternalsVisibleTo("ArtsReport.Designer.WebAssembly")]
// 跨进程脚本快照复用模板的源生成类型表。
[assembly: InternalsVisibleTo("ArtsReport.Integration")]
