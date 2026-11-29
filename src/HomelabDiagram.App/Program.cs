using HomelabDiagram.App;
using HomelabDiagram.App.Services;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
builder.Services.AddLocalization();
builder.Services.AddSingleton<EditorState>();
builder.Services.AddScoped<JsBridge>();
builder.Services.AddScoped<IconService>();
builder.Services.AddScoped<ExportService>();
builder.Services.AddScoped<ProjectFiles>();

var host = builder.Build();
await Languages.ApplyStoredAsync(host.Services.GetRequiredService<Microsoft.JSInterop.IJSRuntime>());
await host.RunAsync();
