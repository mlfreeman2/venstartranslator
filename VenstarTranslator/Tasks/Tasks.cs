using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;

using Hangfire;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VenstarTranslator.Filters;
using VenstarTranslator.Models.Db;
using VenstarTranslator.Services;

namespace VenstarTranslator;

[ExcludeFromCodeCoverage]
public class Tasks
{
    private IServiceProvider _serviceProvider;

    public Tasks(IServiceProvider sp)
    {
        _serviceProvider = sp;
    }

    [JobDisplayName("Send a Venstar data packet for sensor #{0}")]
    [BroadcastTrackingFilter]
    public void SendDataPacket(uint sensorID)
    {
        using (IServiceScope scope = _serviceProvider.CreateScope())
        using (var dbContext = scope.ServiceProvider.GetRequiredService<VenstarTranslatorDataCache>())
        {
            var sensor = dbContext.Sensors.Include(a => a.Headers).Single(a => a.SensorID == sensorID);
            var sensorOperations = scope.ServiceProvider.GetRequiredService<ISensorOperations>();
            sensorOperations.SendDataPacket(sensor);
            dbContext.SaveChanges();
        }
    }

    /// <summary>
    /// Tells healthchecks.io that the app is alive. Runs through Hangfire on purpose: the sensor
    /// broadcasts depend on it, so a stuck scheduler has to show up as a missed ping too.
    /// </summary>
    [JobDisplayName("Send the app liveness ping")]
    public async Task SendLivenessPing()
    {
        var settings = _serviceProvider.GetRequiredService<ISettingsService>().GetSettings();
        var pingUrl = HealthChecksClient.GetPingUrl(settings, settings.LivenessCheckUuid);
        await _serviceProvider.GetRequiredService<IHealthChecksClient>().PingSuccessAsync(pingUrl);
    }
}
