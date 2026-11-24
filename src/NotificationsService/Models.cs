using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace LmsPlatform.NotificationsService;

public class Notification
{
    [BsonId]
    [BsonRepresentation(BsonType.String)]
    public Guid Id { get; set; } = Guid.NewGuid();

    [BsonRepresentation(BsonType.String)]
    public Guid UserId { get; set; }

    public string Message { get; set; } = string.Empty;

    public string Type { get; set; } = "info";

    public string? Link { get; set; }

    public DateTime? Deadline { get; set; }

    public bool IsRead { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class InternalNotificationRequest
{
    public Guid UserId { get; set; }

    public string Message { get; set; } = string.Empty;

    public string Type { get; set; } = "info";

    public DateTime? Deadline { get; set; }

    public string? Link { get; set; }
}

public class InternalNotificationsRequest
{
    public List<InternalNotificationRequest> Items { get; set; } = new();
}
