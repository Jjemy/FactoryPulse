using FactoryPulse.ServiceDefaults;
using FactoryPulse.Telemetry;
using MassTransit;

var builder = WebApplication.CreateBuilder(args);

builder.AddFactoryDefaults();
builder.Services.Configure<TelemetryOptions>(builder.Configuration.GetSection("Telemetry"));
builder.Services.AddSingleton<FaultTracker>();
builder.Services.AddGrpc();

builder.Services.AddFactoryMessaging(builder.Configuration,
    x => x.AddConsumer<MachineRepairedConsumer>().ExcludeFromConfigureEndpoints(),
    (context, cfg) => cfg.ReceiveEndpoint(new TemporaryEndpointDefinition("telemetry"), e =>
        e.ConfigureConsumer<MachineRepairedConsumer>(context)));

var app = builder.Build();

app.MapFactoryDefaults();
app.MapGrpcService<TelemetryGrpcService>();

app.Run();
