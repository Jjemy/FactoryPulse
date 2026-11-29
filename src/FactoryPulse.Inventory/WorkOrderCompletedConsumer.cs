using FactoryPulse.Contracts;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace FactoryPulse.Inventory;

/// <summary>When a work order finishes, the reserved materials are physically used up.</summary>
public sealed class WorkOrderCompletedConsumer(InventoryDbContext db, ILogger<WorkOrderCompletedConsumer> logger)
    : IConsumer<WorkOrderCompleted>
{
    public async Task Consume(ConsumeContext<WorkOrderCompleted> context)
    {
        var workOrderId = context.Message.WorkOrderId;
        var reservations = await db.Reservations
            .Where(r => r.WorkOrderId == workOrderId && r.Status == ReservationStatus.Reserved)
            .ToListAsync(context.CancellationToken);

        if (reservations.Count == 0)
        {
            return;
        }

        var skus = reservations.Select(r => r.Sku).ToList();
        var materials = await db.Materials.Where(m => skus.Contains(m.Sku)).ToDictionaryAsync(m => m.Sku, context.CancellationToken);

        foreach (var reservation in reservations)
        {
            var material = materials[reservation.Sku];
            material.OnHand -= reservation.Quantity;
            material.Reserved -= reservation.Quantity;
            reservation.Status = ReservationStatus.Consumed;

            if (material.IsLowStock)
            {
                logger.LogWarning("LOW STOCK: {Sku} has {OnHand} {Unit} left (minimum {Minimum})",
                    material.Sku, material.OnHand, material.Unit, material.Minimum);
            }
        }

        await db.SaveChangesAsync(context.CancellationToken);
        logger.LogInformation("Consumed materials of completed work order {WorkOrderId}", workOrderId);
    }
}
