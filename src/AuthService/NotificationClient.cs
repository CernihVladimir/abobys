using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LmsPlatform.AuthService;

public class NotificationClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly HttpClient _http;
    private readonly IConfiguration _config;
    private readonly ILogger<NotificationClient> _logger;

    public NotificationClient(HttpClient http, IConfiguration config, ILogger<NotificationClient> logger)
    {
        _http = http;
        _config = config;
        _logger = logger;
    }

    private string ApiKey => _config["Internal:ApiKey"]
        ?? Environment.GetEnvironmentVariable("INTERNAL_API_KEY")
        ?? string.Empty;

    public Task NotifyAsync(Guid userId, string message, string type = "info", DateTime? deadline = null, string? link = null)
    {
        return NotifyManyAsync(new[] { userId }, message, type, deadline, link);
    }

    public async Task NotifyManyAsync(IEnumerable<Guid> userIds, string message, string type = "info", DateTime? deadline = null, string? link = null)
    {
        var items = userIds.Distinct().Select(id => new
        {
            userId = id,
            message,
            type,
            deadline,
            link
        }).ToList();

        if (items.Count == 0)
        {
            return;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "internal/notifications")
            {
                Content = JsonContent.Create(new { items }, options: JsonOptions)
            };
            request.Headers.Add("X-Internal-ApiKey", ApiKey);
            await _http.SendAsync(request);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Не удалось отправить уведомления через NotificationsService.");
        }
    }

    public async Task DeleteForUserAsync(Guid userId)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, $"internal/notifications/users/{userId}");
            request.Headers.Add("X-Internal-ApiKey", ApiKey);
            await _http.SendAsync(request);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Не удалось удалить уведомления пользователя {UserId}.", userId);
        }
    }
}
