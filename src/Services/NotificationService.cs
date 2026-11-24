using LmsPlatform.Data;
using MongoDB.Driver;

namespace LmsPlatform.Services;

public class NotificationService
{
    private readonly Db _db;

    public NotificationService(Db db)
    {
        _db = db;
    }

    public Task NotifyAsync(Guid userId, string message, string type = "info", DateTime? deadline = null, string? link = null)
    {
        return _db.Notifications.InsertOneAsync(new Notification
        {
            UserId = userId,
            Message = message,
            Type = type,
            Deadline = deadline,
            Link = link
        });
    }

    public async Task NotifyRoleAsync(UserRole role, string message, string type = "info", string? link = null)
    {
        var users = await _db.Users.Find(u => u.Role == role).ToListAsync();
        if (users.Count == 0)
        {
            return;
        }

        await _db.Notifications.InsertManyAsync(users.Select(u => new Notification
        {
            UserId = u.Id,
            Message = message,
            Type = type,
            Link = link
        }));
    }

    public Task<List<Notification>> GetAsync(Guid userId)
    {
        return _db.Notifications
            .Find(n => n.UserId == userId)
            .SortByDescending(n => n.CreatedAt)
            .ToListAsync();
    }

    public Task<long> GetUnreadCountAsync(Guid userId)
    {
        return _db.Notifications.CountDocumentsAsync(n => n.UserId == userId && !n.IsRead);
    }

    public async Task<bool> MarkReadAsync(Guid userId, Guid id)
    {
        var result = await _db.Notifications.UpdateOneAsync(
            n => n.Id == id && n.UserId == userId,
            Builders<Notification>.Update.Set(n => n.IsRead, true));

        return result.MatchedCount > 0;
    }

    public async Task MarkAllReadAsync(Guid userId)
    {
        await _db.Notifications.UpdateManyAsync(
            n => n.UserId == userId && !n.IsRead,
            Builders<Notification>.Update.Set(n => n.IsRead, true));
    }
}
