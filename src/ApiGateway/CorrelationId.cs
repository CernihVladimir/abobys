using System.Diagnostics;
using Serilog.Context;

namespace LmsPlatform.ApiGateway;

/// <summary>
/// Correlation ID + trace ID для сквозной трассировки запросов между сервисами.
/// </summary>
public static class CorrelationId
{
    public const string HeaderName = "X-Correlation-Id";

    /// <summary>
    /// Берёт входящий X-Correlation-Id или генерирует новый, прокидывает его
    /// в ответ, в исходящие заголовки (для YARP) и в Serilog LogContext.
    /// </summary>
    public static IApplicationBuilder UseCorrelationId(this IApplicationBuilder app)
        => app.Use(async (context, next) =>
        {
            var incoming = context.Request.Headers[HeaderName].FirstOrDefault();
            var correlationId = string.IsNullOrWhiteSpace(incoming)
                ? Guid.NewGuid().ToString("N")
                : incoming;

            // чтобы YARP/HttpClient несли тот же идентификатор дальше
            context.Request.Headers[HeaderName] = correlationId;
            context.Response.Headers[HeaderName] = correlationId;
            context.Items[HeaderName] = correlationId;

            var traceId = Activity.Current?.TraceId.ToString();

            using (LogContext.PushProperty("CorrelationId", correlationId))
            using (LogContext.PushProperty("TraceId", traceId ?? correlationId))
            {
                await next();
            }
        });
}

/// <summary>
/// Добавляет X-Correlation-Id к исходящим HTTP-вызовам (если сервис calling другие сервисы).
/// </summary>
public sealed class CorrelationIdHandler(IHttpContextAccessor httpContextAccessor) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        if (httpContextAccessor.HttpContext?.Items[CorrelationId.HeaderName] is string correlationId
            && !request.Headers.Contains(CorrelationId.HeaderName))
        {
            request.Headers.TryAddWithoutValidation(CorrelationId.HeaderName, correlationId);
        }

        return base.SendAsync(request, cancellationToken);
    }
}
