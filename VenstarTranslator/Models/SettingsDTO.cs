using System.Diagnostics.CodeAnalysis;

namespace VenstarTranslator.Models;

[ExcludeFromCodeCoverage]
public class SettingsDTO
{
    public const int MinFailureThreshold = 1;
    public const int MaxFailureThreshold = 15;
    public const int DefaultFailureThreshold = 3;

    public string InstanceName { get; set; }
    public string HealthChecksMode { get; set; }           // "none", "saas", or "selfhosted"
    public string HealthChecksSelfHostedUrl { get; set; }  // only used when mode = "selfhosted"
    public string HealthChecksApiKey { get; set; }

    // The Nth consecutive failed broadcast of a sensor is the first one reported as a failure
    public int HealthChecksFailureThreshold { get; set; } = DefaultFailureThreshold;

    // Set by the app when it creates its own liveness check; ignored in PUT /api/settings
    public string LivenessCheckUuid { get; set; }
}
