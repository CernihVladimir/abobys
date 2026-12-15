using System.Threading.RateLimiting;
using LmsPlatform.ApiGateway;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Prometheus;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;
using Yarp.ReverseProxy.Transforms;

var builder = WebApplication.CreateBuilder(args);

// Serilog: структурированные JSON-логи в stdout
var logLevel = Enum.TryParse<LogEventLevel>(
    Environment.GetEnvironmentVariable("LOG_LEVEL"), true, out var parsedLevel)
        ? parsedLevel
        : LogEventLevel.Information;

builder.Host.UseSerilog((context, configuration) => configuration
    .MinimumLevel.Is(logLevel)
    .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
    .MinimumLevel.Override("Microsoft.Hosting.Lifetime", LogEventLevel.Information)
    .Enrich.FromLogContext()
    .Enrich.WithProperty("Service", "gateway")
    .Enrich.WithProperty("Environment", context.HostingEnvironment.EnvironmentName)
    .WriteTo.Console(new CompactJsonFormatter()));

builder.Services.AddHttpContextAccessor();
builder.Services.AddTransient<CorrelationIdHandler>();

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
    {
        var key = context.Connection.RemoteIpAddress?.ToString() ?? "anonymous";
        return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 200,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    });
});

builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
    .AddTransforms(transform =>
    {
        // нижестоящий сервис тоже пишет X-Correlation-Id - оставляем одно значение
        transform.AddResponseTransform(async context =>
        {
            if (context.HttpContext.Items[CorrelationId.HeaderName] is string correlationId)
            {
                context.HttpContext.Response.Headers[CorrelationId.HeaderName] = correlationId;
            }
        });
    });

var app = builder.Build();

app.UseCorrelationId();

var staticRoot = builder.Configuration["StaticRoot"]
    ?? Path.Combine(app.Environment.ContentRootPath, "..", "wwwroot");

var fileProvider = new PhysicalFileProvider(Path.GetFullPath(staticRoot));
app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = fileProvider });
app.UseStaticFiles(new StaticFileOptions { FileProvider = fileProvider });

app.UseSerilogRequestLogging();
app.UseHttpMetrics();
app.UseRateLimiter();

app.MapGet("/health", () => Results.Ok(new { service = "gateway", status = "ok" }));
app.MapMetrics("/metrics");
app.MapReverseProxy();

app.Run();
