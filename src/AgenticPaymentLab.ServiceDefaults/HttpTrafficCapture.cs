using System.Diagnostics;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;
using OpenTelemetry;
using OpenTelemetry.Instrumentation.AspNetCore;
using OpenTelemetry.Instrumentation.Http;

namespace Microsoft.Extensions.Hosting;

// Captures full HTTP traffic (headers + bodies) so it is visible in the Aspire dashboard:
//   Option A - Structured Logs: ASP.NET Core HTTP logging (incoming) + HttpBodyLoggingHandler (outgoing HttpClient).
//   Option B - Traces: every header as a span attribute (incoming + outgoing) and request/response bodies
//              as span attributes on incoming requests.
//
// On by default in Development only. Override with config "Diagnostics:CaptureHttpTraffic": true/false.
// WARNING: this records Authorization headers, tokens and payment data unredacted. Never enable in production.
internal static class HttpTrafficCapture
{
    internal const int MaxBodyBytes = 64 * 1024;

    public static bool IsEnabled(IHostApplicationBuilder builder) =>
        builder.Configuration.GetValue("Diagnostics:CaptureHttpTraffic", builder.Environment.IsDevelopment());

    public static void AddHttpTrafficCapture(this IHostApplicationBuilder builder)
    {
        // ---- Option A: logs -------------------------------------------------------------------
        builder.Services.AddHttpLogging(o =>
        {
            o.LoggingFields = HttpLoggingFields.All;
            o.RequestBodyLogLimit = MaxBodyBytes;
            o.ResponseBodyLogLimit = MaxBodyBytes;
            o.CombineLogs = true;

            // HTTP logging redacts any header not in these allow-lists.
            foreach (var h in CommonRequestHeaders) o.RequestHeaders.Add(h);
            foreach (var h in CommonResponseHeaders) o.ResponseHeaders.Add(h);

            o.MediaTypeOptions.AddText("application/problem+json");
            o.MediaTypeOptions.AddText("application/x-www-form-urlencoded");
        });
        builder.Services.AddHttpLoggingInterceptor<SkipHealthChecksInterceptor>();
        builder.Logging.AddFilter("Microsoft.AspNetCore.HttpLogging", LogLevel.Information);
        builder.Logging.AddFilter(typeof(HttpBodyLoggingHandler).FullName, LogLevel.Information);

        // Outgoing HttpClient calls. Added after the resilience/service-discovery handlers, so it is the
        // innermost handler: it logs every retry attempt and shows the resolved URI.
        builder.Services.AddTransient<HttpBodyLoggingHandler>();
        builder.Services.ConfigureHttpClientDefaults(http => http.AddHttpMessageHandler<HttpBodyLoggingHandler>());

        // Puts UseHttpLogging + the body-tracing middleware at the very start of every service's pipeline,
        // so requests rejected by later middleware (e.g. WebBotAuth) are captured too.
        builder.Services.AddTransient<IStartupFilter, HttpTrafficStartupFilter>();

        // ---- Option B: span attributes --------------------------------------------------------
        builder.Services.Configure<AspNetCoreTraceInstrumentationOptions>(o =>
        {
            o.EnrichWithHttpRequest = (activity, req) => SetHeaderTags(activity, "http.request.header.", req.Headers);
            o.EnrichWithHttpResponse = (activity, res) => SetHeaderTags(activity, "http.response.header.", res.Headers);
        });
        builder.Services.Configure<HttpClientTraceInstrumentationOptions>(o =>
        {
            o.EnrichWithHttpRequestMessage = (activity, req) =>
            {
                SetHeaderTags(activity, "http.request.header.", req.Headers);
                if (req.Content is not null) SetHeaderTags(activity, "http.request.header.", req.Content.Headers);
            };
            o.EnrichWithHttpResponseMessage = (activity, res) =>
            {
                SetHeaderTags(activity, "http.response.header.", res.Headers);
                SetHeaderTags(activity, "http.response.header.", res.Content.Headers);
            };
        });
    }

    internal static bool IsSkippedPath(PathString path) =>
        path.StartsWithSegments(Extensions.HealthEndpointPath) || path.StartsWithSegments(Extensions.AlivenessEndpointPath);

    internal static bool IsTextual(string? contentType) =>
        contentType is not null
        && !contentType.StartsWith("text/event-stream", StringComparison.OrdinalIgnoreCase)
        && (contentType.StartsWith("text/", StringComparison.OrdinalIgnoreCase)
            || contentType.Contains("json", StringComparison.OrdinalIgnoreCase)
            || contentType.Contains("xml", StringComparison.OrdinalIgnoreCase)
            || contentType.Contains("x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase));

    internal static string Truncate(string text) =>
        text.Length <= MaxBodyBytes ? text : string.Concat(text.AsSpan(0, MaxBodyBytes), "…[truncated]");

    internal static async Task<string> ReadLimitedAsync(Stream stream, CancellationToken ct)
    {
        var buffer = new byte[MaxBodyBytes + 1];
        int total = 0, read;
        while (total < buffer.Length && (read = await stream.ReadAsync(buffer.AsMemory(total), ct)) > 0)
            total += read;

        return total > MaxBodyBytes
            ? Encoding.UTF8.GetString(buffer, 0, MaxBodyBytes) + "…[truncated]"
            : Encoding.UTF8.GetString(buffer, 0, total);
    }

    internal static string FormatHeaders(HttpRequestMessage req) =>
        FormatHeaders(req.Content is null ? req.Headers : req.Headers.Concat(req.Content.Headers));

    internal static string FormatHeaders(HttpResponseMessage res) =>
        FormatHeaders(res.Headers.Concat(res.Content.Headers));

    private static string FormatHeaders(IEnumerable<KeyValuePair<string, IEnumerable<string>>> headers) =>
        string.Join('\n', headers.Select(h => $"{h.Key}: {string.Join(", ", h.Value)}"));

    private static void SetHeaderTags(Activity activity, string prefix, IHeaderDictionary headers)
    {
        foreach (var (key, value) in headers)
            activity.SetTag(prefix + key.ToLowerInvariant(), value.ToString());
    }

    private static void SetHeaderTags(Activity activity, string prefix, System.Net.Http.Headers.HttpHeaders headers)
    {
        foreach (var (key, value) in headers)
            activity.SetTag(prefix + key.ToLowerInvariant(), string.Join(", ", value));
    }

    private static readonly string[] CommonRequestHeaders =
    [
        "Authorization", "Cookie", "Origin", "Referer", "Signature", "Signature-Input", "Signature-Agent",
        "traceparent", "tracestate", "baggage", "X-Forwarded-For", "X-Forwarded-Proto", "X-Forwarded-Host",
        "X-Correlation-Id", "X-Request-Id", "Idempotency-Key", "X-Api-Key", "If-None-Match", "If-Match",
    ];

    private static readonly string[] CommonResponseHeaders =
    [
        "Set-Cookie", "Location", "ETag", "Retry-After", "WWW-Authenticate", "Content-Encoding",
        "X-Correlation-Id", "X-Request-Id", "Idempotency-Key",
    ];
}

internal sealed class HttpTrafficStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.UseHttpLogging();
        app.UseMiddleware<HttpBodyTracingMiddleware>();
        next(app);
    };
}

internal sealed class SkipHealthChecksInterceptor : IHttpLoggingInterceptor
{
    public ValueTask OnRequestAsync(HttpLoggingInterceptorContext logContext)
    {
        if (HttpTrafficCapture.IsSkippedPath(logContext.HttpContext.Request.Path))
            logContext.LoggingFields = HttpLoggingFields.None;
        return ValueTask.CompletedTask;
    }

    public ValueTask OnResponseAsync(HttpLoggingInterceptorContext logContext) => ValueTask.CompletedTask;
}

// Option B, incoming: adds http.request.body / http.response.body attributes to the ASP.NET Core server span.
internal sealed class HttpBodyTracingMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext ctx)
    {
        var activity = Activity.Current;
        if (activity is null
            || !activity.IsAllDataRequested
            || HttpTrafficCapture.IsSkippedPath(ctx.Request.Path)
            || ctx.WebSockets.IsWebSocketRequest
            || ctx.Request.Headers.Accept.ToString().Contains("text/event-stream", StringComparison.OrdinalIgnoreCase))
        {
            await next(ctx);
            return;
        }

        if (HttpTrafficCapture.IsTextual(ctx.Request.ContentType) && ctx.Request.ContentLength is not 0)
        {
            ctx.Request.EnableBuffering();
            activity.SetTag("http.request.body", await HttpTrafficCapture.ReadLimitedAsync(ctx.Request.Body, ctx.RequestAborted));
            ctx.Request.Body.Position = 0;
        }

        // Buffer the response so it can be read, then copy it to the real stream.
        var original = ctx.Response.Body;
        await using var buffer = new MemoryStream();
        ctx.Response.Body = buffer;
        try
        {
            await next(ctx);
        }
        finally
        {
            ctx.Response.Body = original;
            if (buffer.Length > 0 && HttpTrafficCapture.IsTextual(ctx.Response.ContentType))
            {
                buffer.Position = 0;
                activity.SetTag("http.response.body", await HttpTrafficCapture.ReadLimitedAsync(buffer, CancellationToken.None));
            }
            buffer.Position = 0;
            await buffer.CopyToAsync(original, ctx.RequestAborted);
        }
    }
}

// Option A, outgoing: logs each HttpClient request/response (headers + bodies). The log entry carries the
// current trace id, so it shows up under "View logs" for the trace in the Aspire dashboard.
internal sealed class HttpBodyLoggingHandler(ILogger<HttpBodyLoggingHandler> logger) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        // Sdk.SuppressInstrumentation is set while the OTLP exporter sends telemetry. Logging those
        // calls would create a feedback loop (log -> export -> log ...).
        if (Sdk.SuppressInstrumentation || !logger.IsEnabled(LogLevel.Information))
            return await base.SendAsync(request, ct);

        var requestBody = await ReadBodyAsync(request.Content, ct);

        HttpResponseMessage response;
        try
        {
            response = await base.SendAsync(request, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex,
                "Outgoing HTTP {Method} {Uri} failed\n--- Request headers ---\n{RequestHeaders}\n--- Request body ---\n{RequestBody}",
                request.Method, request.RequestUri, HttpTrafficCapture.FormatHeaders(request), requestBody);
            throw;
        }

        var responseBody = await ReadBodyAsync(response.Content, ct);

        logger.LogInformation(
            "Outgoing HTTP {Method} {Uri} -> {StatusCode}\n--- Request headers ---\n{RequestHeaders}\n--- Request body ---\n{RequestBody}\n--- Response headers ---\n{ResponseHeaders}\n--- Response body ---\n{ResponseBody}",
            request.Method, request.RequestUri, (int)response.StatusCode,
            HttpTrafficCapture.FormatHeaders(request), requestBody,
            HttpTrafficCapture.FormatHeaders(response), responseBody);

        return response;
    }

    private static async Task<string?> ReadBodyAsync(HttpContent? content, CancellationToken ct)
    {
        if (content is null) return null;

        var mediaType = content.Headers.ContentType?.MediaType;
        if (!HttpTrafficCapture.IsTextual(mediaType))
            return content.Headers.ContentLength is 0 ? "" : $"[{mediaType ?? "unknown"} body not captured]";

        // Buffering lets the body be read here and still be sent / read by the caller afterwards.
        await content.LoadIntoBufferAsync(ct);
        return HttpTrafficCapture.Truncate(await content.ReadAsStringAsync(ct));
    }
}
