using System.Security.Claims;

namespace LmsPlatform.AuthService;

public static class AuthHelpers
{
    public static Guid UserId(ClaimsPrincipal user)
    {
        return Guid.Parse(user.FindFirst(ClaimTypes.NameIdentifier)!.Value);
    }

    public static UserRole UserRoleOf(ClaimsPrincipal user)
    {
        return Enum.Parse<UserRole>(user.FindFirst(ClaimTypes.Role)!.Value);
    }

    public static string? ValidateUser(string? fullName, string? email, string? password)
    {
        if (string.IsNullOrWhiteSpace(fullName) || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            return "Заполните ФИО, email и пароль.";
        }

        if (!email.Contains('@') || !email.Contains('.'))
        {
            return "Некорректный email.";
        }

        if (password.Length < 6)
        {
            return "Пароль должен содержать минимум 6 символов.";
        }

        return null;
    }

    public static object UserView(User user)
    {
        return new
        {
            user.Id,
            user.Email,
            user.FullName,
            user.Role,
            user.CreatedAt
        };
    }

    public static bool InternalAuthorized(HttpContext context, IConfiguration config)
    {
        var expected = config["Internal:ApiKey"] ?? Environment.GetEnvironmentVariable("INTERNAL_API_KEY");
        if (string.IsNullOrEmpty(expected))
        {
            return true;
        }

        return context.Request.Headers.TryGetValue("X-Internal-ApiKey", out var provided)
            && provided == expected;
    }
}
