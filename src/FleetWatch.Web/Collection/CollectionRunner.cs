using FleetWatch.Core.Modules.Printers;
using FleetWatch.Core.Modules.Totems;
using FleetWatch.Core.Monitoring;
using FleetWatch.Storage;
using FleetWatch.Web.Configuration;
using FleetWatch.Web.Demo;

namespace FleetWatch.Web.Collection;

public sealed class CollectionRunner(SqliteInventory inventory, MonitoringStore store,
    FleetWatchSettings settings, MonitoringOptions options, DemoTelemetry demo,
    IEnumerable<IMonitorProbe> probes, TimeProvider clock, ILogger<CollectionRunner> logger) : BackgroundService
{
    private readonly Dictionary<string, IMonitorProbe> registered = probes.ToDictionary(probe => probe.Module, StringComparer.Ordinal);
    private readonly HashSet<string> allowed = new(options.AllowedAddresses, StringComparer.Ordinal);

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.DemoMode && !options.EnableLiveCollection)
        {
            return Task.CompletedTask;
        }

        return Task.WhenAll(
            RunModuleAsync(PrinterModule.Id, options.PrinterIntervalSeconds, stoppingToken),
            RunModuleAsync(TotemModule.Id, options.TotemIntervalSeconds, stoppingToken),
            RunRetentionAsync(stoppingToken));
    }

    private async Task RunModuleAsync(string module, int seconds, CancellationToken stoppingToken)
    {
        try
        {
            if (settings.DemoMode)
            {
                await Task.Delay(TimeSpan.FromSeconds(seconds), clock, stoppingToken);
            }

            while (!stoppingToken.IsCancellationRequested)
            {
                await RunOnceAsync(module, stoppingToken);
                await Task.Delay(TimeSpan.FromSeconds(seconds), clock, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal host shutdown.
        }
    }

    public async Task RunOnceAsync(string module, CancellationToken stoppingToken)
    {
        var started = clock.GetUtcNow();
        var observed = 0;
        var unobserved = 0;
        string? failure = null;
        try
        {
            store.WriteCollector(new(module, started, null, null, null, null, settings.DemoMode));
            var devices = inventory.ReadAll().Where(device => device.Module == module).ToArray();
            if (!settings.DemoMode && !registered.ContainsKey(module))
            {
                failure = "ProbeUnavailable";
                return;
            }

            await Parallel.ForEachAsync(devices, new ParallelOptions
            {
                MaxDegreeOfParallelism = options.ConcurrencyPerModule,
                CancellationToken = stoppingToken
            }, async (device, cancellationToken) =>
            {
                var timestamp = clock.GetUtcNow();
                var result = await ReadWithDeadlineAsync(device, timestamp, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                store.Record(device.Id, timestamp, result, module == PrinterModule.Id
                    ? (prior, next) => ReplacementRule.SuspectedSupplies(prior, next, options.PrematureReplacementAbove)
                    : null, device, module == PrinterModule.Id
                    ? (prior, next) => ReplacementRule.AcceptableSupplies(prior, next, options.PrematureReplacementAbove)
                    : null);
                if (result.Outcome == AttemptOutcome.Observed)
                {
                    Interlocked.Increment(ref observed);
                }
                else
                {
                    Interlocked.Increment(ref unobserved);
                }
            });
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            failure = "Cancelled";
        }
        catch (Exception error)
        {
            failure = "RunFailed";
            logger.LogError("Collection cycle failed for {Module}. Error type: {ErrorType}", module, error.GetType().Name);
        }
        finally
        {
            try
            {
                store.WriteCollector(new(module, started, clock.GetUtcNow(), observed, unobserved, failure, settings.DemoMode));
            }
            catch (Exception error)
            {
                logger.LogError("Could not record {Module} collector health. Error type: {ErrorType}", module, error.GetType().Name);
            }
            logger.LogInformation("Finished {Module} cycle. Observed: {Observed}, unobserved: {Unobserved}, outcome: {Outcome}",
                module, observed, unobserved, failure ?? "Completed");
        }
    }

    private async Task<ProbeResult> ReadWithDeadlineAsync(InventoryDevice device, DateTimeOffset now, CancellationToken stop)
    {
        if (settings.DemoMode)
        {
            return demo.Sample(device, now);
        }

        if (device.Address.Length == 0)
        {
            return new(AttemptOutcome.Error, DeviceCondition.Unknown, "NoAddress");
        }

        if (!options.EnableLiveCollection || !allowed.Contains(device.Address))
        {
            return new(AttemptOutcome.Error, DeviceCondition.Unknown, "TargetNotAllowed");
        }

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(options.TimeoutSeconds), clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stop, deadline.Token);
        try
        {
            var result = await registered[device.Module].CollectAsync(device, linked.Token);
            linked.Token.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            return new(AttemptOutcome.TimedOut, DeviceCondition.Unknown, "CollectionTimeout");
        }
        catch (Exception error)
        {
            logger.LogWarning("Probe failed for {Module}. Error type: {ErrorType}", device.Module, error.GetType().Name);
            return new(AttemptOutcome.Error, DeviceCondition.Unknown, "ProbeError");
        }
    }

    private async Task RunRetentionAsync(CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    store.PurgeBefore(clock.GetUtcNow().AddDays(-options.RetentionDays));
                }
                catch (Exception error)
                {
                    logger.LogError("Retention failed. Error type: {ErrorType}", error.GetType().Name);
                }

                await Task.Delay(TimeSpan.FromDays(1), clock, stop);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Normal host shutdown.
        }
    }
}
