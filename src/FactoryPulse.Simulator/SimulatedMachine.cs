using FactoryPulse.Contracts.Grpc;

namespace FactoryPulse.Simulator;

public sealed class SimulatorOptions
{
    public string TelemetryUrl { get; set; } = "http://localhost:8081";
    public string? MachineId { get; set; }
    public string Lines { get; set; } = "LINE-1,LINE-2";
    public int IntervalMs { get; set; } = 1000;
    public double FaultProbability { get; set; } = 0.003;
    public int FaultDurationReadings { get; set; } = 15;
}

/// <summary>
/// A fake machine: normally 60–75°C and 2–4 mm/s producing 1–3 units per reading; now and then
/// it overheats for a while and produces nothing.
/// </summary>
public sealed class SimulatedMachine(string machineId, string lineId, SimulatorOptions options)
{
    private readonly Random _random = new();
    private int _overheatingReadingsLeft;

    public string MachineId { get; } = machineId;
    public string LineId { get; } = lineId;

    public MachineReading NextReading()
    {
        if (_overheatingReadingsLeft == 0 && _random.NextDouble() < options.FaultProbability)
        {
            _overheatingReadingsLeft = options.FaultDurationReadings;
        }

        var overheating = _overheatingReadingsLeft > 0;
        if (overheating)
        {
            _overheatingReadingsLeft--;
        }

        return new MachineReading
        {
            MachineId = MachineId,
            LineId = LineId,
            Temperature = overheating ? Between(92, 105) : Between(60, 75),
            Vibration = overheating ? Between(8.5, 12) : Between(2, 4),
            UnitsProduced = overheating ? 0 : _random.Next(1, 4),
            TimestampUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };
    }

    private double Between(double min, double max) => Math.Round(min + _random.NextDouble() * (max - min), 1);

    /// <summary>Each pod picks its line from its name, so scaling the Deployment spreads machines over lines.</summary>
    public static string PickLine(string machineId, string lines)
    {
        var all = lines.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var hash = machineId.Aggregate(17, (h, c) => unchecked(h * 31 + c));
        return all[Math.Abs(hash % all.Length)].ToUpperInvariant();
    }
}
