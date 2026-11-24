using System.Security.Claims;

namespace LmsPlatform.NotificationsService;

public static class AuthHelpers
{
    public static Guid UserId(ClaimsPrincipal user)
    {
        return Guid.Parse(user.FindFirst(ClaimTypes.NameIdentifier)!.Value);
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
