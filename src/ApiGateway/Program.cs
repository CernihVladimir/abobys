using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));

var app = builder.Build();

var staticRoot = builder.Configuration["StaticRoot"]
    ?? Path.Combine(app.Environment.ContentRootPath, "..", "wwwroot");

var fileProvider = new PhysicalFileProvider(Path.GetFullPath(staticRoot));
app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = fileProvider });
app.UseStaticFiles(new StaticFileOptions { FileProvider = fileProvider });

app.MapGet("/health", () => Results.Ok(new { service = "gateway", status = "ok" }));
app.MapReverseProxy();

app.Run();
