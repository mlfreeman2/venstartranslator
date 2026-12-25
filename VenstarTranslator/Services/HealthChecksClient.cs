using System;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json.Linq;
using VenstarTranslator.Models;

namespace VenstarTranslator.Services;

public class HealthChecksClient : IHealthChecksClient
{
    private const int MaxBodyBytes = 10_000;
    private const string AppNamespace = "VenstarTranslator";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<HealthChecksClient> _logger;

    public HealthChecksClient(IHttpClientFactory httpClientFactory, ILogger<HealthChecksClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task PingSuccessAsync(string pingUrl)
    {
        if (string.IsNullOrWhiteSpace(pingUrl))
        {
            return;
        }

        try
        {
            using var client = _httpClientFactory.CreateClient("HealthChecks");
            await client.GetAsync(pingUrl);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send healthchecks.io success ping to {Url}", pingUrl);
        }
    }

    public Task PingFailureAsync(string pingUrl, string body) => PostPingAsync(pingUrl, "fail", body);

    /// <summary>
    /// Record an event in the check's history without changing its status or resetting its timer.
    /// </summary>
    public Task PingLogAsync(string pingUrl, string body) => PostPingAsync(pingUrl, "log", body);

    private async Task PostPingAsync(string pingUrl, string signal, string body)
    {
        if (string.IsNullOrWhiteSpace(pingUrl))
        {
            return;
        }

        try
        {
            using var client = _httpClientFactory.CreateClient("HealthChecks");
            var truncated = TruncateBody(body);
            var content = new StringContent(truncated, Encoding.UTF8, "text/plain");
            await client.PostAsync($"{pingUrl}/{signal}", content);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send healthchecks.io {Signal} ping to {Url}", signal, pingUrl);
        }
    }

    /// <summary>
    /// Report one failed broadcast. Below the configured number of consecutive failures it is only
    /// logged on the check; from that number on it marks the check as down.
    /// </summary>
    internal static Task ReportBroadcastFailureAsync(IHealthChecksClient client, SettingsDTO settings, string pingUrl, int consecutiveFailures, string body)
    {
        // Clamped because settings.json can be edited by hand
        var threshold = Math.Clamp(settings.HealthChecksFailureThreshold, SettingsDTO.MinFailureThreshold, SettingsDTO.MaxFailureThreshold);

        return consecutiveFailures >= threshold
            ? client.PingFailureAsync(pingUrl, body)
            : client.PingLogAsync(pingUrl, $"Failure {consecutiveFailures} of {threshold} before alerting: {body}");
    }

    public async Task<string> CreateCheckAsync(string apiBaseUrl, string apiKey, string name, int timeout, int grace)
    {
        try
        {
            var response = await SendManagementRequestAsync(
                HttpMethod.Post, $"{apiBaseUrl}/checks/", apiKey,
                new JObject { ["name"] = name, ["timeout"] = timeout, ["grace"] = grace });
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            var obj = JObject.Parse(json);
            var pingUrl = obj["ping_url"]?.Value<string>();
            if (pingUrl == null)
            {
                return null;
            }

            // ping_url is like "https://host/ping/<uuid>" — extract the last segment
            return pingUrl.Split('/').Last();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to create healthchecks.io check '{Name}'", name);
            return null;
        }
    }

    public async Task<bool> RenameCheckAsync(string apiBaseUrl, string apiKey, string uuid, string newName)
    {
        try
        {
            var response = await SendManagementRequestAsync(
                HttpMethod.Post, $"{apiBaseUrl}/checks/{uuid}", apiKey,
                new JObject { ["name"] = newName });
            response.EnsureSuccessStatusCode();
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to rename healthchecks.io check '{Uuid}' to '{Name}'", uuid, newName);
            return false;
        }
    }

    public async Task PauseCheckAsync(string apiBaseUrl, string apiKey, string uuid)
    {
        try
        {
            var response = await SendManagementRequestAsync(
                HttpMethod.Post, $"{apiBaseUrl}/checks/{uuid}/pause", apiKey);
            response.EnsureSuccessStatusCode();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to pause healthchecks.io check '{Uuid}'", uuid);
        }
    }

    public async Task UnpauseCheckAsync(string apiBaseUrl, string apiKey, string uuid)
    {
        try
        {
            var response = await SendManagementRequestAsync(
                HttpMethod.Post, $"{apiBaseUrl}/checks/{uuid}/resume", apiKey);
            response.EnsureSuccessStatusCode();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to unpause healthchecks.io check '{Uuid}'", uuid);
        }
    }

    public async Task UpdateCheckScheduleAsync(string apiBaseUrl, string apiKey, string uuid, int timeout, int grace)
    {
        try
        {
            var response = await SendManagementRequestAsync(
                HttpMethod.Post, $"{apiBaseUrl}/checks/{uuid}", apiKey,
                new JObject { ["timeout"] = timeout, ["grace"] = grace });
            response.EnsureSuccessStatusCode();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to update schedule for healthchecks.io check '{Uuid}'", uuid);
        }
    }

    public async Task DeleteCheckAsync(string apiBaseUrl, string apiKey, string uuid)
    {
        try
        {
            var response = await SendManagementRequestAsync(
                HttpMethod.Delete, $"{apiBaseUrl}/checks/{uuid}", apiKey);
            response.EnsureSuccessStatusCode();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to delete healthchecks.io check '{Uuid}'", uuid);
        }
    }

    private const string SaasPingBaseUrl = "https://hc-ping.com";
    private const string SaasApiBaseUrl = "https://healthchecks.io/api/v3";

    /// <summary>
    /// Get the ping base URL based on the healthchecks mode.
    /// Returns null if mode is "none" or not configured.
    /// </summary>
    internal static string GetPingBaseUrl(SettingsDTO settings)
    {
        return settings?.HealthChecksMode switch
        {
            "saas" => SaasPingBaseUrl,
            "selfhosted" when !string.IsNullOrWhiteSpace(settings.HealthChecksSelfHostedUrl)
                => settings.HealthChecksSelfHostedUrl.TrimEnd('/'),
            _ => null
        };
    }

    /// <summary>
    /// Build the full ping URL for a check based on the healthchecks mode.
    /// SaaS ping URLs have no path prefix (https://hc-ping.com/{uuid});
    /// self-hosted instances serve pings at {baseUrl}/ping/{uuid}.
    /// Returns null if mode is "none", not configured, or uuid is blank.
    /// </summary>
    internal static string GetPingUrl(SettingsDTO settings, string uuid)
    {
        if (string.IsNullOrWhiteSpace(uuid))
        {
            return null;
        }

        return settings?.HealthChecksMode switch
        {
            "saas" => $"{SaasPingBaseUrl}/{uuid}",
            "selfhosted" when !string.IsNullOrWhiteSpace(settings.HealthChecksSelfHostedUrl)
                => $"{settings.HealthChecksSelfHostedUrl.TrimEnd('/')}/ping/{uuid}",
            _ => null
        };
    }

    /// <summary>
    /// Get the management API base URL based on the healthchecks mode.
    /// For SaaS, returns the healthchecks.io API URL.
    /// For self-hosted, derives from the self-hosted URL (scheme+host+port + /api/v3).
    /// Returns null if mode is "none" or not configured.
    /// </summary>
    internal static string GetApiBaseUrl(SettingsDTO settings)
    {
        return settings?.HealthChecksMode switch
        {
            "saas" => SaasApiBaseUrl,
            "selfhosted" when !string.IsNullOrWhiteSpace(settings.HealthChecksSelfHostedUrl)
                => DeriveApiBaseUrl(settings.HealthChecksSelfHostedUrl),
            _ => null
        };
    }

    private static string DeriveApiBaseUrl(string selfHostedUrl)
    {
        var uri = new Uri(selfHostedUrl);
        var port = uri.IsDefaultPort ? "" : $":{uri.Port}";
        return $"{uri.Scheme}://{uri.Host}{port}/api/v3";
    }

    private async Task<HttpResponseMessage> SendManagementRequestAsync(
        HttpMethod method, string url, string apiKey, JObject body = null)
    {
        using var client = _httpClientFactory.CreateClient("HealthChecks");
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Add("X-Api-Key", apiKey);
        if (body != null)
        {
            request.Content = new StringContent(body.ToString(), Encoding.UTF8, "application/json");
        }
        return await client.SendAsync(request);
    }

    /// <summary>
    /// Build a failure body from a non-VenstarTranslatorException.
    /// Includes exception type + message, the first 4 stack frames,
    /// then skips to the first 4 frames from our source code (if any).
    /// </summary>
    internal static string BuildFailureBody(Exception ex)
    {
        var sb = new StringBuilder();
        sb.Append(ex.GetType().FullName);
        sb.Append(": ");
        sb.AppendLine(ex.Message);

        if (ex.StackTrace == null)
        {
            return sb.ToString();
        }

        var frames = ex.StackTrace.Split('\n')
            .Select(f => f.TrimEnd('\r'))
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .ToArray();

        const int maxLeadingFrames = 4;
        const int maxAppFrames = 4;

        // Take the first 4 frames (top of call stack, where exception originated)
        var leadingFrames = frames.Take(maxLeadingFrames).ToArray();
        foreach (var frame in leadingFrames)
        {
            sb.AppendLine(frame);
        }

        // Look for app frames in the remaining stack
        var remainingFrames = frames.Skip(maxLeadingFrames).ToArray();
        var appFrames = remainingFrames
            .Where(f => f.Contains(AppNamespace))
            .Take(maxAppFrames)
            .ToArray();

        if (appFrames.Length > 0)
        {
            var skippedCount = remainingFrames.TakeWhile(f => !f.Contains(AppNamespace)).Count();
            if (skippedCount > 0)
            {
                sb.AppendLine($"   ... (skipped {skippedCount} runtime frames)");
            }
            foreach (var frame in appFrames)
            {
                sb.AppendLine(frame);
            }
        }

        return sb.ToString();
    }

    internal static string TruncateBody(string body)
    {
        if (string.IsNullOrEmpty(body))
        {
            return string.Empty;
        }

        var bytes = Encoding.UTF8.GetBytes(body);
        if (bytes.Length <= MaxBodyBytes)
        {
            return body;
        }

        // Truncate at a UTF-8 safe boundary
        var truncated = Encoding.UTF8.GetString(bytes, 0, MaxBodyBytes);
        while (Encoding.UTF8.GetByteCount(truncated) > MaxBodyBytes)
        {
            truncated = truncated[..^1];
        }
        return truncated + "\n[truncated]";
    }
}
