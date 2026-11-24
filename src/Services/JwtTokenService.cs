using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace LmsPlatform.Services;

public class JwtTokenService
{
    private readonly IConfiguration _config;

    public JwtTokenService(IConfiguration config)
    {
        _config = config;
    }

    public string CreateToken(User user)
    {
        var key = _config["Jwt:SigningKey"] ?? "SuperSecretJwtSigningKeyForLmsPlatformProject2026!";
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Email, user.Email),
            new Claim(ClaimTypes.Name, user.FullName),
            new Claim(ClaimTypes.Role, user.Role.ToString())
        };

        var token = new JwtSecurityToken(
            issuer: _config["Jwt:Issuer"],
            audience: _config["Jwt:Audience"],
            claims: claims,
            expires: DateTime.UtcNow.AddDays(_config.GetValue("Jwt:ExpiryDays", 7)),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)),
                SecurityAlgorithms.HmacSha256));

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public object AuthResponse(User user)
    {
        var days = _config.GetValue("Jwt:ExpiryDays", 7);

        return new
        {
            token = CreateToken(user),
            userId = user.Id,
            email = user.Email,
            fullName = user.FullName,
            role = user.Role.ToString(),
            expiresAt = DateTime.UtcNow.AddDays(days)
        };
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

    public static Guid UserId(ClaimsPrincipal user)
    {
        return Guid.Parse(user.FindFirst(ClaimTypes.NameIdentifier)!.Value);
    }

    public static UserRole UserRoleOf(ClaimsPrincipal user)
    {
        return Enum.Parse<UserRole>(user.FindFirst(ClaimTypes.Role)!.Value);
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
}
