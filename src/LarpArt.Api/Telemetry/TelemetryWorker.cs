namespace LarpArt.Api.Telemetry;

/// <summary>
/// Takt der Telemetrie: jede Minute das Gezählte speichern, nach jeder vollen Stunde packen und senden, dazwischen alle
/// 15 Minuten einen neuen Versuch für Wartendes (nach einem Ausfall von larp-art.eu). Beim Beenden wird noch gespeichert.
/// </summary>
public sealed class TelemetryWorker(TelemetryService telemetry, TelemetryRecorder recorder, TimeProvider time, ILogger<TelemetryWorker> logger)
    : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        DateTime? lastRunHour = null;
        var lastRun = DateTime.MinValue;
        using var timer = new PeriodicTimer(Tick, time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                var now = time.GetUtcNow().UtcDateTime;
                try
                {
                    if (recorder.CurrentHour != lastRunHour || now - lastRun >= RetryInterval)
                    {
                        await telemetry.RunAsync(stoppingToken);
                        lastRunHour = recorder.CurrentHour;
                        lastRun = now;
                    }
                    else
                    {
                        await telemetry.FlushAsync(stoppingToken);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Telemetrie: Durchlauf fehlgeschlagen.");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await telemetry.FlushAsync(cancellationToken);
    }
}
