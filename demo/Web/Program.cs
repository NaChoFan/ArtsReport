using Demo.Web;

// Web 服务只属于 Web Demo；桌面/命令行集成不需要运行它。
await WebDemo.Build(args).RunAsync();
