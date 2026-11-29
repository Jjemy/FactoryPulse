using System.Data;
using FactoryPulse.Contracts.Grpc;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;

namespace FactoryPulse.Inventory;

public sealed class InventoryGrpcService(InventoryDbContext db, ILogger<InventoryGrpcService> logger)
    : InventoryGrpc.InventoryGrpcBase
{
    public override async Task<ReserveMaterialsReply> ReserveMaterials(ReserveMaterialsRequest request, ServerCallContext context)
    {
        if (!Guid.TryParse(request.WorkOrderId, out var workOrderId))
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "work_order_id must be a GUID"));
        }

        var ct = context.CancellationToken;

        // Idempotent: a retried call for the same work order must not reserve twice.
        if (await db.Reservations.AnyAsync(r => r.WorkOrderId == workOrderId, ct))
        {
            return new ReserveMaterialsReply { Success = true };
        }

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var skus = request.Lines.Select(l => l.Sku).ToList();
        var materials = await db.Materials.Where(m => skus.Contains(m.Sku)).ToDictionaryAsync(m => m.Sku, ct);

        var shortages = FindShortages(request.Lines, materials);
        if (shortages.Count > 0)
        {
            var reason = "Not enough material: " + string.Join(", ", shortages);
            logger.LogWarning("Work order {WorkOrderId} blocked. {Reason}", workOrderId, reason);
            return new ReserveMaterialsReply { Success = false, Reason = reason };
        }

        foreach (var line in request.Lines)
        {
            materials[line.Sku].Reserved += line.Quantity;
            db.Reservations.Add(new Reservation
            {
                Id = Guid.NewGuid(),
                WorkOrderId = workOrderId,
                Sku = line.Sku,
                Quantity = line.Quantity,
                Status = ReservationStatus.Reserved,
                CreatedAt = DateTime.UtcNow
            });
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        logger.LogInformation("Reserved materials for work order {WorkOrderId}", workOrderId);
        return new ReserveMaterialsReply { Success = true };
    }

    private static List<string> FindShortages(IEnumerable<MaterialLine> lines, IReadOnlyDictionary<string, Material> materials)
    {
        var shortages = new List<string>();
        foreach (var line in lines)
        {
            if (!materials.TryGetValue(line.Sku, out var material))
            {
                shortages.Add($"{line.Sku} (unknown)");
            }
            else if (material.Available < line.Quantity)
            {
                shortages.Add($"{line.Sku} (need {line.Quantity:0.##}, available {material.Available:0.##})");
            }
        }

        return shortages;
    }
}
