using ArtsReport.Designer.WebAssembly;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Designer.WebAssembly.Services;
using ArtsReport.Layout;
using Microsoft.JSInterop;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

WebAssemblyHostBuilder builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");
builder.Services.AddSingleton<IReportTextMeasurer>(services => new BrowserReportTextMeasurer((IJSInProcessRuntime)services.GetRequiredService<IJSRuntime>()));
builder.Services.AddSingleton(services => new DesignerState(
    services.GetRequiredService<IReportTextMeasurer>(), services.GetRequiredService<IJSRuntime>()));

await builder.Build().RunAsync();
