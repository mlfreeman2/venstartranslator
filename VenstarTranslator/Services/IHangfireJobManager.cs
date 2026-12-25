namespace VenstarTranslator.Services;

public interface IHangfireJobManager
{
    void AddOrUpdateRecurringJob(string jobId, string cronExpression, uint sensorID);
    void AddOrUpdateLivenessJob();
    void RemoveRecurringJob(string jobId);
}
