using FactoryPulse.Inventory;
using FactoryPulse.ServiceDefaults;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.AddFactoryDefaults();
builder.Services.AddDbContext<InventoryDbContext>(o =>
    o.UseSqlServer(builder.Configuration.GetConnectionString("Inventory")));
builder.Services.AddGrpc();
builder.Services.AddFactoryMessaging(builder.Configuration,
    x => x.AddConsumer<WorkOrderCompletedConsumer>());

var app = builder.Build();

await app.EnsureDatabaseAsync<InventoryDbContext>();

app.MapFactoryDefaults();
app.MapGrpcService<InventoryGrpcService>();
app.MapInventoryEndpoints();

app.Run();
