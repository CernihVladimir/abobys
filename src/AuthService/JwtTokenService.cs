using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace LmsPlatform.AuthService;

public class JwtTokenService
{
    private readonly IConfiguration _config;

    public JwtTokenService(IConfiguration config)
    {
        _config = config;
    }

    private int ExpiryDays => _config.GetValue<int?>("Jwt:ExpiryDays")
        ?? (int.TryParse(Environment.GetEnvironmentVariable("JWT_EXPIRY_DAYS"), out var days) ? days : 7);

    public string CreateToken(User user)
    {
        var key = _config["Jwt:SigningKey"]
            ?? _config["JWT_SECRET_KEY"]
            ?? "SuperSecretJwtSigningKeyForLmsPlatformProject2026!";

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Email, user.Email),
            new Claim(ClaimTypes.Name, user.FullName),
            new Claim(ClaimTypes.Role, user.Role.ToString())
        };

        var token = new JwtSecurityToken(
            issuer: _config["Jwt:Issuer"] ?? _config["JWT_ISSUER"] ?? "LmsPlatformApi",
            audience: _config["Jwt:Audience"] ?? _config["JWT_AUDIENCE"] ?? "LmsPlatformClients",
            claims: claims,
            expires: DateTime.UtcNow.AddDays(ExpiryDays),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)),
                SecurityAlgorithms.HmacSha256));

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public object AuthResponse(User user)
    {
        var days = ExpiryDays;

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
}
