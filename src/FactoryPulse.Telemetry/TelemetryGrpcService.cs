using FactoryPulse.Contracts;
using FactoryPulse.Contracts.Grpc;
using Grpc.Core;
using MassTransit;
using Microsoft.Extensions.Options;

namespace FactoryPulse.Telemetry;

public sealed class TelemetryGrpcService(IPublishEndpoint bus,
                                         FaultTracker faults,
                                         IOptions<TelemetryOptions> options,
                                         ILogger<TelemetryGrpcService> logger)
    : TelemetryGrpc.TelemetryGrpcBase
{
    private readonly TelemetryOptions _limits = options.Value;

    public override async Task<StreamAck> StreamReadings(IAsyncStreamReader<MachineReading> requestStream, ServerCallContext context)
    {
        var count = 0;
        string? machineId = null;

        await foreach (var reading in requestStream.ReadAllAsync(context.CancellationToken))
        {
            if (machineId is null)
            {
                machineId = reading.MachineId;
                logger.LogInformation("Machine {Machine} on {Line} connected", reading.MachineId, reading.LineId);
            }

            count++;
            await HandleReadingAsync(reading, context.CancellationToken);
        }

        logger.LogInformation("Machine {Machine} disconnected after {Count} readings", machineId, count);
        return new StreamAck { ReadingsReceived = count };
    }

    private async Task HandleReadingAsync(MachineReading reading, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reading.MachineId) || string.IsNullOrWhiteSpace(reading.LineId)
            || reading.UnitsProduced < 0 || reading.UnitsProduced > _limits.MaxUnitsPerReading)
        {
            logger.LogWarning("Rejected invalid reading from {Machine} ({Units} units)", reading.MachineId, reading.UnitsProduced);
            return;
        }

        var at = DateTimeOffset.FromUnixTimeMilliseconds(reading.TimestampUnixMs).UtcDateTime;
        var reason = CheckLimits(reading);

        if (reason is not null && faults.MarkFaulted(reading.MachineId, reason, reading.Temperature, reading.Vibration))
        {
            logger.LogWarning("FAULT on {Machine} ({Line}): {Reason}", reading.MachineId, reading.LineId, reason);
            await bus.Publish(new MachineFault(reading.MachineId, reading.LineId, reason, reading.Temperature, reading.Vibration, at), ct);
            return;
        }

        // A faulted machine stays down until a technician closes its ticket.
        if (faults.IsFaulted(reading.MachineId))
        {
            var reminder = faults.TakeDueReminder(reading.MachineId, TimeSpan.FromSeconds(_limits.FaultReminderSeconds));
            if (reminder is not null)
            {
                await bus.Publish(new MachineFault(reading.MachineId, reading.LineId, reminder.Reason, reminder.Temperature, reminder.Vibration, at), ct);
            }

            return;
        }

        if (reason is not null || reading.UnitsProduced <= 0)
        {
            return;
        }

        await bus.Publish(new UnitsProduced(reading.MachineId, reading.LineId, reading.UnitsProduced, at), ct);
    }

    private string? CheckLimits(MachineReading reading)
    {
        if (reading.Temperature > _limits.MaxTemperature)
        {
            return $"Overheating: {reading.Temperature:0.0}°C > {_limits.MaxTemperature}°C";
        }

        if (reading.Vibration > _limits.MaxVibration)
        {
            return $"High vibration: {reading.Vibration:0.0} mm/s > {_limits.MaxVibration} mm/s";
        }

        return null;
    }
}
