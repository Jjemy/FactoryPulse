using FactoryPulse.Contracts.Grpc;
using FactoryPulse.Production;
using FactoryPulse.ServiceDefaults;
using MassTransit;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.AddFactoryDefaults();
builder.Services.AddDbContext<ProductionDbContext>(o =>
    o.UseSqlServer(builder.Configuration.GetConnectionString("Production")));
builder.Services.AddScoped<WorkOrderService>();
builder.Services.AddGrpcClient<InventoryGrpc.InventoryGrpcClient>(o =>
    o.Address = new Uri(builder.Configuration["Services:InventoryGrpc"]!));

builder.Services.AddFactoryMessaging(builder.Configuration,
    x =>
    {
        x.AddConsumer<UnitsProducedConsumer>().ExcludeFromConfigureEndpoints();
        x.AddConsumer<LineFaultConsumer>().ExcludeFromConfigureEndpoints();
        x.AddConsumer<LineRepairedConsumer>().ExcludeFromConfigureEndpoints();
        x.AddConsumer<MaterialsRestockedConsumer>().ExcludeFromConfigureEndpoints();
    },
    (context, cfg) => cfg.ReceiveEndpoint("production-events", e =>
    {
        // One message at a time: progress, pause and resume updates to a work order stay in order.
        e.PrefetchCount = 1;
        e.ConcurrentMessageLimit = 1;
        e.ConfigureConsumer<UnitsProducedConsumer>(context);
        e.ConfigureConsumer<LineFaultConsumer>(context);
        e.ConfigureConsumer<LineRepairedConsumer>(context);
        e.ConfigureConsumer<MaterialsRestockedConsumer>(context);
    }));

var app = builder.Build();

await app.EnsureDatabaseAsync<ProductionDbContext>();

app.MapFactoryDefaults();
app.MapWorkOrderEndpoints();

app.Run();
