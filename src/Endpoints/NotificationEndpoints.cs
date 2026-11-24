using System.Security.Claims;
using LmsPlatform.Services;

namespace LmsPlatform.Endpoints;

public static class NotificationEndpoints
{
    public static void MapNotifications(RouteGroupBuilder api)
    {
        api.MapGet("/notifications", async (ClaimsPrincipal user, NotificationService notifications) =>
        {
            return Results.Ok(await notifications.GetAsync(JwtTokenService.UserId(user)));
        }).RequireAuthorization();

        api.MapGet("/notifications/unread-count", async (ClaimsPrincipal user, NotificationService notifications) =>
        {
            var count = await notifications.GetUnreadCountAsync(JwtTokenService.UserId(user));
            return Results.Ok(new { count });
        }).RequireAuthorization();

        api.MapPut("/notifications/{id:guid}/read", async (Guid id, ClaimsPrincipal user, NotificationService notifications) =>
        {
            var isRead = await notifications.MarkReadAsync(JwtTokenService.UserId(user), id);
            return isRead
                ? Results.Ok(new { id, isRead = true })
                : Results.NotFound(new { message = "Уведомление не найдено." });
        }).RequireAuthorization();

        api.MapPut("/notifications/read-all", async (ClaimsPrincipal user, NotificationService notifications) =>
        {
            await notifications.MarkAllReadAsync(JwtTokenService.UserId(user));
            return Results.NoContent();
        }).RequireAuthorization();
    }
}
