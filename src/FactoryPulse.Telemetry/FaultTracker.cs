using System.Collections.Concurrent;

namespace FactoryPulse.Telemetry;

public sealed class TelemetryOptions
{
    public double MaxTemperature { get; set; } = 90;
    public double MaxVibration { get; set; } = 8;

    /// <summary>A real machine cannot make more than this per reading; anything above is rejected.</summary>
    public int MaxUnitsPerReading { get; set; } = 10;
}

/// <summary>
/// Remembers which machines are faulted so a hot machine raises one MachineFault (not one per second)
/// and its production is ignored until a technician repairs it.
/// </summary>
public sealed class FaultTracker
{
    private readonly ConcurrentDictionary<string, DateTime> _faulted = new();

    public bool IsFaulted(string machineId) => _faulted.ContainsKey(machineId);

    /// <returns>true when this is a new fault.</returns>
    public bool MarkFaulted(string machineId) => _faulted.TryAdd(machineId, DateTime.UtcNow);

    public void Clear(string machineId) => _faulted.TryRemove(machineId, out _);
}
