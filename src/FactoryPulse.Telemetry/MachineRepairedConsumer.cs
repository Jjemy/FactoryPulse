using FactoryPulse.Contracts;
using MassTransit;

namespace FactoryPulse.Telemetry;

/// <summary>
/// Bound to a temporary, per-pod queue (see Program.cs), so every Telemetry replica hears
/// every repair and clears its own in-memory fault cache.
/// </summary>
public sealed class MachineRepairedConsumer(FaultTracker faults, ILogger<MachineRepairedConsumer> logger)
    : IConsumer<MachineRepaired>
{
    public Task Consume(ConsumeContext<MachineRepaired> context)
    {
        faults.Clear(context.Message.MachineId);
        logger.LogInformation("Machine {Machine} repaired, accepting production again", context.Message.MachineId);
        return Task.CompletedTask;
    }
}
