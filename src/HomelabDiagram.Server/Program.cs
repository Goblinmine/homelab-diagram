var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

if (app.Environment.IsDevelopment())
    app.UseWebAssemblyDebugging();

app.MapStaticAssets();
app.MapGet("/api/ping", () => Results.Ok(new { app = "homelab-diagram" }));
app.MapFallbackToFile("index.html");

app.Run();
