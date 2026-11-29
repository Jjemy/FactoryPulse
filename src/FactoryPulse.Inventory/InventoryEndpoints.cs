using FactoryPulse.Contracts;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace FactoryPulse.Inventory;

public sealed record RestockRequest(double Quantity);

public static class InventoryEndpoints
{
    public static void MapInventoryEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/inventory");

        group.MapGet("/", async (InventoryDbContext db) =>
        {
            var materials = await db.Materials.AsNoTracking().OrderBy(m => m.Sku).ToListAsync();
            return materials.Select(m => new
            {
                m.Sku, m.Name, m.Unit, m.OnHand, m.Reserved, m.Available, m.Minimum, LowStock = m.IsLowStock
            });
        });

        group.MapGet("/reservations", async (InventoryDbContext db) =>
            await db.Reservations.AsNoTracking().OrderByDescending(r => r.CreatedAt).Take(100).ToListAsync());

        group.MapPost("/{sku}/restock", async (string sku, RestockRequest request, InventoryDbContext db, IPublishEndpoint bus) =>
        {
            if (request.Quantity <= 0)
            {
                return Results.BadRequest("Quantity must be greater than zero.");
            }

            var material = await db.Materials.FindAsync(sku);
            if (material is null)
            {
                return Results.NotFound();
            }

            material.OnHand += request.Quantity;
            await db.SaveChangesAsync();

            // Blocked work orders waiting for this material can now retry.
            await bus.Publish(new MaterialsRestocked(sku, request.Quantity, DateTime.UtcNow));
            return Results.Ok(new { material.Sku, material.OnHand, material.Available });
        });
    }
}
