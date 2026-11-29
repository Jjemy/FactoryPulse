using Microsoft.EntityFrameworkCore;

namespace FactoryPulse.Production;

public sealed record CreateWorkOrderRequest(string Product, int Quantity, string LineId);

public static class WorkOrderEndpoints
{
    public static void MapWorkOrderEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/workorders");

        group.MapGet("/", async (WorkOrderStatus? status, ProductionDbContext db) =>
        {
            var query = db.WorkOrders.AsNoTracking();
            if (status is not null)
            {
                query = query.Where(w => w.Status == status);
            }

            return await query.OrderByDescending(w => w.CreatedAt).Take(100).ToListAsync();
        });

        group.MapGet("/{id:guid}", async (Guid id, ProductionDbContext db) =>
            await db.WorkOrders.FindAsync(id) is { } order ? Results.Ok(order) : Results.NotFound());

        group.MapGet("/products", () => BillOfMaterials.KnownProducts);

        group.MapGet("/lines", async (ProductionDbContext db) =>
        {
            var down = await db.DownMachines.AsNoTracking().ToListAsync();
            return down.GroupBy(d => d.LineId).Select(g => new { LineId = g.Key, DownMachines = g.Select(d => d.MachineId) });
        });

        group.MapPost("/", async (CreateWorkOrderRequest request, ProductionDbContext db, WorkOrderService service, CancellationToken ct) =>
        {
            if (request.Quantity <= 0 || string.IsNullOrWhiteSpace(request.LineId))
            {
                return Results.BadRequest("Quantity must be positive and LineId is required.");
            }

            if (!BillOfMaterials.TryGet(request.Product, out _))
            {
                return Results.BadRequest($"Unknown product. Known: {string.Join(", ", BillOfMaterials.KnownProducts)}");
            }

            var order = new WorkOrder
            {
                Id = Guid.NewGuid(),
                Product = request.Product.ToUpperInvariant(),
                LineId = request.LineId.ToUpperInvariant(),
                Quantity = request.Quantity,
                CreatedAt = DateTime.UtcNow
            };

            await service.TryStartAsync(order, ct);
            db.WorkOrders.Add(order);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/workorders/{order.Id}", order);
        });

        group.MapPost("/{id:guid}/retry", async (Guid id, ProductionDbContext db, WorkOrderService service, CancellationToken ct) =>
        {
            var order = await db.WorkOrders.FindAsync([id], ct);
            if (order is null)
            {
                return Results.NotFound();
            }

            if (order.Status != WorkOrderStatus.Blocked)
            {
                return Results.Conflict("Only blocked work orders can be retried.");
            }

            await service.TryStartAsync(order, ct);
            await db.SaveChangesAsync(ct);
            return Results.Ok(order);
        });
    }
}
