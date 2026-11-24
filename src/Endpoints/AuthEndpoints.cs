using System.Security.Claims;
using LmsPlatform.Data;
using LmsPlatform.Services;
using MongoDB.Driver;

namespace LmsPlatform.Endpoints;

public static class AuthEndpoints
{
    public static void MapAuth(RouteGroupBuilder api)
    {
        api.MapPost("/auth/register", async (RegisterRequest req, Db db, NotificationService notifications, JwtTokenService tokens) =>
        {
            var error = JwtTokenService.ValidateUser(req.FullName, req.Email, req.Password);
            if (error is not null)
            {
                return Results.BadRequest(new { message = error });
            }

            if (req.Role == UserRole.Admin)
            {
                return Results.BadRequest(new { message = "Регистрация администратора недоступна." });
            }

            var email = req.Email!.Trim().ToLowerInvariant();
            if (await db.Users.Find(u => u.Email == email).AnyAsync())
            {
                return Results.BadRequest(new { message = "Пользователь с таким email уже существует." });
            }

            var user = new User
            {
                Email = email,
                FullName = req.FullName!.Trim(),
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(req.Password!),
                Role = req.Role
            };

            await db.Users.InsertOneAsync(user);
            await notifications.NotifyAsync(user.Id, $"Добро пожаловать, {user.FullName}! Аккаунт создан.", "account");

            return Results.Ok(tokens.AuthResponse(user));
        });

        api.MapPost("/auth/login", async (LoginRequest req, Db db, JwtTokenService tokens) =>
        {
            if (string.IsNullOrWhiteSpace(req.Email) || string.IsNullOrWhiteSpace(req.Password))
            {
                return Results.BadRequest(new { message = "Введите email и пароль." });
            }

            var email = req.Email.Trim().ToLowerInvariant();
            var user = await db.Users.Find(u => u.Email == email).FirstOrDefaultAsync();

            if (user is null || !BCrypt.Net.BCrypt.Verify(req.Password, user.PasswordHash))
            {
                return Results.Json(new { message = "Неверный email или пароль." }, statusCode: 401);
            }

            return Results.Ok(tokens.AuthResponse(user));
        });

        api.MapGet("/auth/me", async (ClaimsPrincipal user, Db db) =>
        {
            var current = await db.Users.Find(u => u.Id == JwtTokenService.UserId(user)).FirstOrDefaultAsync();
            return current is null
                ? Results.NotFound(new { message = "Пользователь не найден." })
                : Results.Ok(JwtTokenService.UserView(current));
        }).RequireAuthorization();
    }
}
