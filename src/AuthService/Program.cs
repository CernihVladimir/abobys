using System.Text;
using System.Text.Json.Serialization;
using LmsPlatform.AuthService;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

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
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddSingleton<Db>();
builder.Services.AddScoped<JwtTokenService>();

builder.Services.AddHttpClient<NotificationClient>(client =>
    client.BaseAddress = new Uri(builder.Configuration["Services:Notifications"] ?? "http://localhost:5083/"));

builder.Services.AddHttpClient<CourseClient>(client =>
    client.BaseAddress = new Uri(builder.Configuration["Services:Courses"] ?? "http://localhost:5082/"));

var app = builder.Build();

app.UseSwagger();
app.UseSwaggerUI(options => options.RoutePrefix = "swagger");

app.UseAuthentication();
app.UseAuthorization();

var api = app.MapGroup("/api");

api.MapGet("/health", () => Results.Ok(new { service = "auth", status = "ok" }));
AuthEndpoints.MapAuth(api);

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<Db>();
    await db.InitAsync(app.Configuration, app.Logger);
}

app.Run();
