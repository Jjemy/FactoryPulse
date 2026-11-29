using FactoryPulse.Contracts.Grpc;
using Grpc.Net.Client;
using Microsoft.Extensions.Options;

namespace FactoryPulse.Simulator;

/// <summary>Keeps one gRPC client stream open to Telemetry and pushes a reading every interval; reconnects on failure.</summary>
public sealed class MachineWorker(IOptions<SimulatorOptions> options, ILogger<MachineWorker> logger) : BackgroundService
{
    private readonly SimulatorOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var machineId = string.IsNullOrWhiteSpace(_options.MachineId) ? Environment.MachineName.ToLowerInvariant() : _options.MachineId;
        var machine = new SimulatedMachine(machineId, SimulatedMachine.PickLine(machineId, _options.Lines), _options);

        using var channel = GrpcChannel.ForAddress(_options.TelemetryUrl);
        var client = new TelemetryGrpc.TelemetryGrpcClient(channel);
        logger.LogInformation("Machine {Machine} on {Line} streaming to {Url}", machine.MachineId, machine.LineId, _options.TelemetryUrl);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await StreamAsync(client, machine, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning("Stream to Telemetry failed ({Message}); reconnecting in 5s", ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task StreamAsync(TelemetryGrpc.TelemetryGrpcClient client, SimulatedMachine machine, CancellationToken ct)
    {
        using var call = client.StreamReadings(cancellationToken: ct);

        while (!ct.IsCancellationRequested)
        {
            var reading = machine.NextReading();
            await call.RequestStream.WriteAsync(reading, ct);

            if (reading.Temperature > 90)
            {
                logger.LogWarning("{Machine} is overheating: {Temp}°C", machine.MachineId, reading.Temperature);
            }

            await Task.Delay(_options.IntervalMs, ct);
        }
    }
}
