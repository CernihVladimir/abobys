using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LmsPlatform.AuthService;

public class CourseClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly HttpClient _http;
    private readonly IConfiguration _config;
    private readonly ILogger<CourseClient> _logger;

    public CourseClient(HttpClient http, IConfiguration config, ILogger<CourseClient> logger)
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

    public async Task<CourseInfo?> GetCourseAsync(Guid id)
    {
        try
        {
            using var request = Request(HttpMethod.Get, $"internal/courses/{id}");
            using var response = await _http.SendAsync(request);
            return response.IsSuccessStatusCode
                ? await response.Content.ReadFromJsonAsync<CourseInfo>(JsonOptions)
                : null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Не удалось получить курс {CourseId} из CoursesService.", id);
            return null;
        }
    }

    public async Task<long> CountCoursesAsync(Guid teacherId)
    {
        try
        {
            using var request = Request(HttpMethod.Get, $"internal/users/{teacherId}/courses/count");
            using var response = await _http.SendAsync(request);
            var result = await response.Content.ReadFromJsonAsync<CountResponse>(JsonOptions);
            return result?.Count ?? 0;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Не удалось получить число курсов преподавателя {TeacherId}.", teacherId);
            return 0;
        }
    }

    public async Task CleanupUserAsync(Guid userId)
    {
        try
        {
            using var request = Request(HttpMethod.Delete, $"internal/users/{userId}/cleanup");
            await _http.SendAsync(request);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Не удалось очистить данные пользователя {UserId} в CoursesService.", userId);
        }
    }

    public async Task<List<EnrollmentInfo>> GetEnrollmentsAsync(Guid userId)
    {
        try
        {
            using var request = Request(HttpMethod.Get, $"internal/users/{userId}/enrollments");
            using var response = await _http.SendAsync(request);
            return await response.Content.ReadFromJsonAsync<List<EnrollmentInfo>>(JsonOptions) ?? new List<EnrollmentInfo>();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Не удалось получить зачисления пользователя {UserId}.", userId);
            return new List<EnrollmentInfo>();
        }
    }

    public async Task<EnrollmentInfo?> CreateEnrollmentAsync(Guid userId, Guid courseId, double progress)
    {
        try
        {
            using var request = Request(HttpMethod.Post, $"internal/users/{userId}/enrollments");
            request.Content = JsonContent.Create(new { courseId, progressPercentage = progress }, options: JsonOptions);
            using var response = await _http.SendAsync(request);
            return response.IsSuccessStatusCode
                ? await response.Content.ReadFromJsonAsync<EnrollmentInfo>(JsonOptions)
                : null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Не удалось зачислить пользователя {UserId} на курс {CourseId}.", userId, courseId);
            return null;
        }
    }

    public async Task<EnrollmentInfo?> UpdateProgressAsync(Guid userId, Guid courseId, double progress)
    {
        try
        {
            using var request = Request(HttpMethod.Put, $"internal/users/{userId}/enrollments/{courseId}");
            request.Content = JsonContent.Create(new { progressPercentage = progress }, options: JsonOptions);
            using var response = await _http.SendAsync(request);
            return response.IsSuccessStatusCode
                ? await response.Content.ReadFromJsonAsync<EnrollmentInfo>(JsonOptions)
                : null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Не удалось обновить прогресс пользователя {UserId} на курсе {CourseId}.", userId, courseId);
            return null;
        }
    }

    public async Task DeleteEnrollmentAsync(Guid userId, Guid courseId)
    {
        try
        {
            using var request = Request(HttpMethod.Delete, $"internal/users/{userId}/enrollments/{courseId}");
            await _http.SendAsync(request);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Не удалось удалить зачисление пользователя {UserId} на курс {CourseId}.", userId, courseId);
        }
    }

    public async Task<CourseStatsInternal> GetStatsAsync()
    {
        try
        {
            using var request = Request(HttpMethod.Get, "internal/stats");
            using var response = await _http.SendAsync(request);
            return await response.Content.ReadFromJsonAsync<CourseStatsInternal>(JsonOptions) ?? new CourseStatsInternal();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Не удалось получить статистику CoursesService.");
            return new CourseStatsInternal();
        }
    }

    private class CountResponse
    {
        public long Count { get; set; }
    }
}
