using FactoryPulse.Contracts.Grpc;
using Microsoft.EntityFrameworkCore;

namespace FactoryPulse.Production;

public sealed class WorkOrderService(ProductionDbContext db,
                                     InventoryGrpc.InventoryGrpcClient inventory,
                                     ILogger<WorkOrderService> logger)
{
    /// <summary>
    /// Asks Inventory (gRPC) to reserve the materials. Started when reserved, Blocked when not,
    /// and Paused right away if the line has a machine down.
    /// </summary>
    public async Task TryStartAsync(WorkOrder order, CancellationToken ct)
    {
        BillOfMaterials.TryGet(order.Product, out var bom);

        var request = new ReserveMaterialsRequest { WorkOrderId = order.Id.ToString() };
        request.Lines.AddRange(bom.Select(b => new MaterialLine { Sku = b.Sku, Quantity = b.PerUnit * order.Quantity }));

        var reply = await inventory.ReserveMaterialsAsync(request, cancellationToken: ct);
        if (!reply.Success)
        {
            order.Status = WorkOrderStatus.Blocked;
            order.StatusReason = reply.Reason;
            return;
        }

        var lineIsDown = await db.DownMachines.AnyAsync(d => d.LineId == order.LineId, ct);
        order.Status = lineIsDown ? WorkOrderStatus.Paused : WorkOrderStatus.Started;
        order.StatusReason = lineIsDown ? "Line has a machine down" : null;
        logger.LogInformation("Work order {Id} for {Quantity} x {Product} on {Line} is {Status}",
            order.Id, order.Quantity, order.Product, order.LineId, order.Status);
    }
}
