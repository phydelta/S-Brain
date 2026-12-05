using Microsoft.Extensions.Hosting;

namespace SBrain.Service;

internal sealed class InstallationBackup(
    InstallationOptions options,
    InstallationState state,
    TimeProvider clock,
    ILogger<InstallationBackup> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var parts = options.BackupTime.Split(':');
            var hour = int.Parse(parts[0]);
            var minute = int.Parse(parts[1]);
            var now = clock.GetUtcNow();
            var next = new DateTimeOffset(now.Year, now.Month, now.Day, hour, minute, 0,
                TimeSpan.Zero);
            if (next <= now)
            {
                next = next.AddDays(1);
            }
            try
            {
                await Task.Delay(next - now, clock, stoppingToken);
                var completed = clock.GetUtcNow();
                var path = state.CreateBackup(options.BackupDirectory, completed, options.BackupKeep);
                state.RecordBackup(completed, path, true);
                logger.LogInformation("Copia del estado completada.");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error)
            {
                var failed = clock.GetUtcNow();
                state.RecordBackup(failed, null, false);
                logger.LogWarning("No se pudo completar la copia del estado ({ErrorType}).",
                    error.GetType().Name);
            }
        }
    }

    internal string CreateNow()
    {
        var now = clock.GetUtcNow();
        try
        {
            var path = state.CreateBackup(options.BackupDirectory, now, options.BackupKeep);
            state.RecordBackup(now, path, true);
            return path;
        }
        catch (Exception)
        {
            state.RecordBackup(now, null, false);
            throw;
        }
    }
}
