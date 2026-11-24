using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LmsPlatform.CoursesService;

public class AuthClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly HttpClient _http;
    private readonly IConfiguration _config;
    private readonly ILogger<AuthClient> _logger;

    public AuthClient(HttpClient http, IConfiguration config, ILogger<AuthClient> logger)
    {
        _http = http;
        _config = config;
        _logger = logger;
    }

    private string ApiKey => _config["Internal:ApiKey"]
        ?? Environment.GetEnvironmentVariable("INTERNAL_API_KEY")
        ?? string.Empty;

    private HttpRequestMessage Request(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add("X-Internal-ApiKey", ApiKey);
        return request;
    }

    public async Task<List<UserInfo>> GetUsersAsync(IEnumerable<Guid> ids)
    {
        var values = ids.Distinct().ToList();
        if (values.Count == 0)
        {
            return new List<UserInfo>();
        }

        try
        {
            using var request = Request(HttpMethod.Post, "internal/users/batch");
            request.Content = JsonContent.Create(new { ids = values }, options: JsonOptions);
            using var response = await _http.SendAsync(request);
            return await response.Content.ReadFromJsonAsync<List<UserInfo>>(JsonOptions) ?? new List<UserInfo>();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Не удалось получить пользователей из AuthService.");
            return new List<UserInfo>();
        }
    }

    public async Task<Dictionary<Guid, UserInfo>> GetUserMapAsync(IEnumerable<Guid> ids)
    {
        var users = await GetUsersAsync(ids);
        return users.ToDictionary(u => u.Id);
    }

    public async Task<List<UserInfo>> GetUsersByRoleAsync(UserRole role)
    {
        try
        {
            using var request = Request(HttpMethod.Get, $"internal/users/by-role?role={role}");
            using var response = await _http.SendAsync(request);
            return await response.Content.ReadFromJsonAsync<List<UserInfo>>(JsonOptions) ?? new List<UserInfo>();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Не удалось получить пользователей с ролью {Role}.", role);
            return new List<UserInfo>();
        }
    }

    public async Task<UserInfo?> GetUserByEmailAsync(string email)
    {
        try
        {
            using var request = Request(HttpMethod.Get, $"internal/users/by-email?email={Uri.EscapeDataString(email)}");
            using var response = await _http.SendAsync(request);
            return response.IsSuccessStatusCode
                ? await response.Content.ReadFromJsonAsync<UserInfo>(JsonOptions)
                : null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Не удалось получить пользователя {Email} из AuthService.", email);
            return null;
        }
    }
}
