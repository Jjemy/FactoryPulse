using FactoryPulse.Maintenance;
using FactoryPulse.ServiceDefaults;
using MassTransit;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.AddFactoryDefaults();
builder.Services.AddDbContext<MaintenanceDbContext>(o =>
    o.UseSqlServer(builder.Configuration.GetConnectionString("Maintenance")));
builder.Services.AddFactoryMessaging(builder.Configuration,
    x => x.AddConsumer<MachineFaultConsumer>((_, c) => c.UseConcurrentMessageLimit(1)));

var app = builder.Build();

await app.EnsureDatabaseAsync<MaintenanceDbContext>();

app.MapFactoryDefaults();
app.MapMaintenanceEndpoints();

app.Run();
