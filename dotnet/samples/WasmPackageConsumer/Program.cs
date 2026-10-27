using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using SurveyBuilder.Client;
using WasmPackageConsumer;
var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.Services.AddSurveyBffClient(new Uri(new Uri(builder.HostEnvironment.BaseAddress), "/"));
await builder.Build().RunAsync();
