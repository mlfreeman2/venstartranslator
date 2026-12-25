using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

using VenstarTranslator.Models;
using VenstarTranslator.Models.Db;
using VenstarTranslator.Models.Enums;

namespace VenstarTranslator.Services;

/// <summary>
/// Creates and maintains the healthchecks.io checks this app owns: one per sensor,
/// plus one "_liveness" check for the app itself. Used at startup and on settings save.
/// </summary>
public static class HealthChecksProvisioner
{
    private const string LivenessName = "_liveness";

    /// <summary>
    /// The liveness ping runs every minute; the grace leaves room for a container update.
    /// </summary>
    internal static readonly (int Timeout, int Grace) LivenessSchedule = (60, 180);

    /// <summary>
    /// How long a sensor check may stay silent before healthchecks.io marks it down by itself.
    /// Tolerated failures go to /log, which does not reset that timer, so timeout + grace has to
    /// outlast <see cref="SettingsDTO.MaxFailureThreshold"/> broadcast intervals. Otherwise the
    /// timer would alert before the configured threshold does.
    /// </summary>
    internal static (int Timeout, int Grace) GetSensorSchedule(SensorPurpose purpose)
    {
        return purpose == SensorPurpose.Outdoor ? (300, 5100) : (60, 1200);
    }

    internal static string BuildSensorCheckName(string instanceName, byte sensorID, string sensorName)
    {
        return BuildCheckName(instanceName, $"[{sensorID}] {sensorName}");
    }

    internal static string BuildLivenessCheckName(string instanceName)
    {
        return BuildCheckName(instanceName, LivenessName);
    }

    private static string BuildCheckName(string instanceName, string suffix)
    {
        return string.IsNullOrWhiteSpace(instanceName)
            ? $"Venstar Translator - {suffix}"
            : $"Venstar Translator - {instanceName} - {suffix}";
    }

    /// <summary>
    /// Create any missing checks, then bring the schedules of the existing ones up to date.
    /// Does nothing without a management API key and an instance name.
    /// </summary>
    public static async Task ProvisionAsync(IHealthChecksClient client, ISettingsService settingsService, SettingsDTO settings,
        VenstarTranslatorDataCache db, IConfiguration config, ILogger logger)
    {
        var apiBase = HealthChecksClient.GetApiBaseUrl(settings);
        var apiKey = settings.HealthChecksApiKey;
        if (apiBase == null || string.IsNullOrWhiteSpace(apiKey))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(settings.InstanceName))
        {
            logger.LogWarning("Healthchecks.io API key is configured but Instance Name is blank. "
                + "Skipping healthcheck management. Set an Instance Name in Settings to enable it.");
            return;
        }

        // Collected before anything is created: new checks already get the right schedule
        var existing = db.Sensors
            .Where(s => s.HealthCheckUuid != null && s.HealthCheckUuid != "")
            .ToList()
            .Select(s => (Uuid: s.HealthCheckUuid, Schedule: GetSensorSchedule(s.Purpose)))
            .ToList();

        if (string.IsNullOrWhiteSpace(settings.LivenessCheckUuid))
        {
            await CreateLivenessCheckAsync(client, settingsService, settings, apiBase, logger);
        }
        else
        {
            existing.Add((settings.LivenessCheckUuid, LivenessSchedule));
        }

        await CreateMissingSensorChecksAsync(client, settings, apiBase, db, config, logger);

        // In the background, because an unreachable healthchecks server would otherwise hold up
        // startup (and with it the sensor broadcasts) for up to 10 seconds per check.
        _ = Task.Run(() => UpdateSchedulesAsync(client, apiBase, apiKey, existing));
    }

    /// <summary>
    /// The liveness check belongs to one healthchecks server. When the settings move to a different
    /// server (or turn the integration off), remove the old check so that it doesn't report the app as down.
    /// </summary>
    public static async Task RetireLivenessCheckAsync(IHealthChecksClient client, SettingsDTO oldSettings, ILogger logger)
    {
        var oldApiBase = HealthChecksClient.GetApiBaseUrl(oldSettings);
        if (oldApiBase == null || string.IsNullOrWhiteSpace(oldSettings.HealthChecksApiKey))
        {
            logger.LogWarning("Can't delete the old healthchecks.io liveness check {Uuid} without an API key. "
                + "Delete it by hand, or it will report this app as down.", oldSettings.LivenessCheckUuid);
            return;
        }

        await client.DeleteCheckAsync(oldApiBase, oldSettings.HealthChecksApiKey, oldSettings.LivenessCheckUuid);
    }

    private static async Task CreateLivenessCheckAsync(IHealthChecksClient client, ISettingsService settingsService,
        SettingsDTO settings, string apiBase, ILogger logger)
    {
        var uuid = await client.CreateCheckAsync(apiBase, settings.HealthChecksApiKey,
            BuildLivenessCheckName(settings.InstanceName), LivenessSchedule.Timeout, LivenessSchedule.Grace);
        if (uuid == null)
        {
            logger.LogWarning("Failed to create the healthchecks.io liveness check. Will retry on next startup or settings save.");
            return;
        }

        settings.LivenessCheckUuid = uuid;
        settingsService.SaveSettings(settings);
        logger.LogInformation("Created healthchecks.io liveness check: {Uuid}", uuid);
    }

    private static async Task CreateMissingSensorChecksAsync(IHealthChecksClient client, SettingsDTO settings, string apiBase,
        VenstarTranslatorDataCache db, IConfiguration config, ILogger logger)
    {
        var apiKey = settings.HealthChecksApiKey;
        var sensorsWithoutUuid = db.Sensors.Where(s => s.HealthCheckUuid == null || s.HealthCheckUuid == "").ToList();
        foreach (var sensor in sensorsWithoutUuid)
        {
            var name = BuildSensorCheckName(settings.InstanceName, sensor.SensorID, sensor.Name);
            var (timeout, grace) = GetSensorSchedule(sensor.Purpose);
            var uuid = await client.CreateCheckAsync(apiBase, apiKey, name, timeout, grace);
            if (uuid == null)
            {
                logger.LogWarning(
                    "Failed to create healthchecks.io check for sensor {SensorID} ({Name}). Will retry on next startup or settings save.",
                    sensor.SensorID, sensor.Name);
                continue;
            }

            sensor.HealthCheckUuid = uuid;
            db.SaveChanges();
            SensorOperations.SyncToJsonFile(config, db);
            logger.LogInformation(
                "Created healthchecks.io check for sensor {SensorID} ({Name}): {Uuid}",
                sensor.SensorID, sensor.Name, uuid);

            if (!sensor.Enabled)
            {
                await client.PauseCheckAsync(apiBase, apiKey, uuid);
            }
        }
    }

    private static async Task UpdateSchedulesAsync(IHealthChecksClient client, string apiBase, string apiKey,
        List<(string Uuid, (int Timeout, int Grace) Schedule)> checks)
    {
        foreach (var (uuid, schedule) in checks)
        {
            await client.UpdateCheckScheduleAsync(apiBase, apiKey, uuid, schedule.Timeout, schedule.Grace);
        }
    }
}
