using MongoDB.Driver;

namespace LmsPlatform.NotificationsService;

public static class InternalEndpoints
{
    public static void MapInternal(RouteGroupBuilder api)
    {
        api.MapPost("/internal/notifications", async (
            HttpContext context, InternalNotificationsRequest req, Db db, IConfiguration config) =>
        {
            if (!AuthHelpers.InternalAuthorized(context, config))
            {
                return Results.StatusCode(StatusCodes.Status401Unauthorized);
            }

            if (req.Items.Count == 0)
            {
                return Results.Ok(new { count = 0 });
            }

            var notifications = req.Items.Select(item => new Notification
            {
                UserId = item.UserId,
                Message = item.Message,
                Type = item.Type,
                Deadline = item.Deadline,
                Link = item.Link
            }).ToList();

            await db.Notifications.InsertManyAsync(notifications);
            return Results.Ok(new { count = notifications.Count });
        });

        api.MapDelete("/internal/notifications/users/{userId:guid}", async (
            Guid userId, HttpContext context, Db db, IConfiguration config) =>
        {
            if (!AuthHelpers.InternalAuthorized(context, config))
            {
                return Results.StatusCode(StatusCodes.Status401Unauthorized);
            }

            await db.Notifications.DeleteManyAsync(n => n.UserId == userId);
            return Results.NoContent();
        });
    }
}
