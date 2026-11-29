using System.Collections.Concurrent;

namespace FactoryPulse.Telemetry;

public sealed class TelemetryOptions
{
    public double MaxTemperature { get; set; } = 90;
    public double MaxVibration { get; set; } = 8;

    /// <summary>A real machine cannot make more than this per reading; anything above is rejected.</summary>
    public int MaxUnitsPerReading { get; set; } = 10;

    /// <summary>
    /// While a machine stays faulted, MachineFault is published again this often. Consumers are
    /// idempotent, so a fault raised before Maintenance/Production were listening still gets handled.
    /// </summary>
    public int FaultReminderSeconds { get; set; } = 60;
}

public sealed record ActiveFault(string Reason, double Temperature, double Vibration, DateTime LastPublishedAt);

/// <summary>
/// Remembers which machines are faulted so a hot machine raises one MachineFault (plus a periodic
/// reminder, not one per second) and its production is ignored until a technician repairs it.
/// </summary>
public sealed class FaultTracker
{
    private readonly ConcurrentDictionary<string, ActiveFault> _faulted = new();

    public bool IsFaulted(string machineId) => _faulted.ContainsKey(machineId);

    /// <returns>true when this is a new fault.</returns>
    public bool MarkFaulted(string machineId, string reason, double temperature, double vibration) =>
        _faulted.TryAdd(machineId, new ActiveFault(reason, temperature, vibration, DateTime.UtcNow));

    /// <summary>Returns the fault when its reminder is due, and records that it is being published now.</summary>
    public ActiveFault? TakeDueReminder(string machineId, TimeSpan interval)
    {
        if (!_faulted.TryGetValue(machineId, out var fault) || DateTime.UtcNow - fault.LastPublishedAt < interval)
        {
            return null;
        }

        var refreshed = fault with { LastPublishedAt = DateTime.UtcNow };
        return _faulted.TryUpdate(machineId, refreshed, fault) ? fault : null;
    }

    public void Clear(string machineId) => _faulted.TryRemove(machineId, out _);
}
