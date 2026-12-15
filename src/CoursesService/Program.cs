using System.Text;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using LmsPlatform.CoursesService;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;
using Prometheus;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;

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
    .Enrich.WithProperty("Service", "courses")
    .Enrich.WithProperty("Environment", context.HostingEnvironment.EnvironmentName)
    .WriteTo.Console(new CompactJsonFormatter()));

builder.Services.AddHttpContextAccessor();
builder.Services.AddTransient<CorrelationIdHandler>();

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

var key = builder.Configuration["Jwt:SigningKey"]
    ?? builder.Configuration["JWT_SECRET_KEY"]
    ?? "SuperSecretJwtSigningKeyForLmsPlatformProject2026!";

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"] ?? builder.Configuration["JWT_ISSUER"] ?? "LmsPlatformApi",
            ValidAudience = builder.Configuration["Jwt:Audience"] ?? builder.Configuration["JWT_AUDIENCE"] ?? "LmsPlatformClients",
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key))
        };
    });

builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
    {
        var key = context.User?.Identity?.IsAuthenticated == true
            ? context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "auth"
            : context.Connection.RemoteIpAddress?.ToString() ?? "anonymous";

        return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 100,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    });
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddSingleton<Db>();
builder.Services.AddScoped<CourseProgressService>();
builder.Services.AddScoped<CourseSeeder>();

builder.Services.AddHttpClient<AuthClient>(client =>
    client.BaseAddress = new Uri(builder.Configuration["Services:Auth"] ?? "http://localhost:5081/"))
    .AddHttpMessageHandler<CorrelationIdHandler>();

builder.Services.AddHttpClient<NotificationClient>(client =>
    client.BaseAddress = new Uri(builder.Configuration["Services:Notifications"] ?? "http://localhost:5083/"))
    .AddHttpMessageHandler<CorrelationIdHandler>();

var app = builder.Build();

app.UseCorrelationId();

app.UseSwagger();
app.UseSwaggerUI(options => options.RoutePrefix = "swagger");

app.UseSerilogRequestLogging();
app.UseHttpMetrics();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

var api = app.MapGroup("/api");

api.MapGet("/health", () => Results.Ok(new { service = "courses", status = "ok" }));
CourseEndpoints.MapCourses(api);
app.MapMetrics("/metrics");

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<Db>();
    await db.InitAsync();

    var seeder = scope.ServiceProvider.GetRequiredService<CourseSeeder>();
    await seeder.SeedAsync(app.Configuration);
}

app.Run();
