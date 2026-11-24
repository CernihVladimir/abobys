using System.Security.Claims;
using MongoDB.Driver;

namespace LmsPlatform.NotificationsService;

public static class NotificationEndpoints
{
    public static void MapNotifications(RouteGroupBuilder api)
    {
        api.MapGet("/notifications", async (ClaimsPrincipal user, Db db) =>
        {
            return Results.Ok(await db.Notifications
                .Find(n => n.UserId == AuthHelpers.UserId(user))
                .SortByDescending(n => n.CreatedAt)
                .ToListAsync());
        }).RequireAuthorization();

        api.MapGet("/notifications/unread-count", async (ClaimsPrincipal user, Db db) =>
        {
            var count = await db.Notifications.CountDocumentsAsync(n => n.UserId == AuthHelpers.UserId(user) && !n.IsRead);
            return Results.Ok(new { count });
        }).RequireAuthorization();

        api.MapPut("/notifications/{id:guid}/read", async (Guid id, ClaimsPrincipal user, Db db) =>
        {
            var result = await db.Notifications.UpdateOneAsync(
                n => n.Id == id && n.UserId == AuthHelpers.UserId(user),
                Builders<Notification>.Update.Set(n => n.IsRead, true));

            return result.MatchedCount == 0
                ? Results.NotFound(new { message = "Уведомление не найдено." })
                : Results.Ok(new { id, isRead = true });
        }).RequireAuthorization();

        api.MapPut("/notifications/read-all", async (ClaimsPrincipal user, Db db) =>
        {
            await db.Notifications.UpdateManyAsync(
                n => n.UserId == AuthHelpers.UserId(user) && !n.IsRead,
                Builders<Notification>.Update.Set(n => n.IsRead, true));

            return Results.NoContent();
        }).RequireAuthorization();
    }
}
