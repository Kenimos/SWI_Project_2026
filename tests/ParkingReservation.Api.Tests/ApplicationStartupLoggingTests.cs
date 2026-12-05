using Microsoft.Extensions.Logging;

namespace ParkingReservation.Api.Tests;

public class ApplicationStartupLoggingTests
{
    [Fact]
    public void Each_application_start_emits_a_restart_log()
    {
        var firstLogger = new RecordingLoggerProvider();
        using (var firstFactory = new ApiFactory(Path.Combine(Path.GetTempPath(), $"parking-startup-{Guid.NewGuid():N}.db"), firstLogger))
        using (firstFactory.CreateClient())
        {
        }

        var secondLogger = new RecordingLoggerProvider();
        using (var secondFactory = new ApiFactory(Path.Combine(Path.GetTempPath(), $"parking-startup-{Guid.NewGuid():N}.db"), secondLogger))
        using (secondFactory.CreateClient())
        {
        }

        Assert.Contains(firstLogger.Entries, entry =>
            entry.Level == LogLevel.Information &&
            entry.Message.Contains("Parking reservation API started.", StringComparison.Ordinal));
        Assert.Contains(secondLogger.Entries, entry =>
            entry.Level == LogLevel.Information &&
            entry.Message.Contains("Parking reservation API started.", StringComparison.Ordinal));
    }
}
