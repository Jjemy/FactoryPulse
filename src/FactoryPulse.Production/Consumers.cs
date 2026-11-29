using FactoryPulse.Contracts;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace FactoryPulse.Production;

// All Production consumers share one queue processed one message at a time (see Program.cs),
// so updates to the same work order never race each other.

public sealed class UnitsProducedConsumer(ProductionDbContext db, ILogger<UnitsProducedConsumer> logger)
    : IConsumer<UnitsProduced>
{
    public async Task Consume(ConsumeContext<UnitsProduced> context)
    {
        var message = context.Message;
        var order = await db.WorkOrders
            .Where(w => w.LineId == message.LineId && w.Status == WorkOrderStatus.Started)
            .OrderBy(w => w.CreatedAt)
            .FirstOrDefaultAsync(context.CancellationToken);

        if (order is null)
        {
            return;
        }

        order.Produced = Math.Min(order.Quantity, order.Produced + message.Units);
        if (order.Produced >= order.Quantity)
        {
            order.Status = WorkOrderStatus.Completed;
            order.CompletedAt = DateTime.UtcNow;
            await context.Publish(new WorkOrderCompleted(order.Id, order.LineId, order.Product, order.Quantity, DateTime.UtcNow));
            logger.LogInformation("Work order {Id} completed ({Quantity} x {Product})", order.Id, order.Quantity, order.Product);
        }

        await db.SaveChangesAsync(context.CancellationToken);
    }
}

public sealed class LineFaultConsumer(ProductionDbContext db, ILogger<LineFaultConsumer> logger)
    : IConsumer<MachineFault>
{
    public async Task Consume(ConsumeContext<MachineFault> context)
    {
        var message = context.Message;
        if (await db.DownMachines.FindAsync([message.MachineId], context.CancellationToken) is null)
        {
            db.DownMachines.Add(new DownMachine { MachineId = message.MachineId, LineId = message.LineId, Since = message.At });
        }

        var running = await db.WorkOrders
            .Where(w => w.LineId == message.LineId && w.Status == WorkOrderStatus.Started)
            .ToListAsync(context.CancellationToken);

        foreach (var order in running)
        {
            order.Status = WorkOrderStatus.Paused;
            order.StatusReason = $"Machine {message.MachineId} fault: {message.Reason}";
        }

        await db.SaveChangesAsync(context.CancellationToken);
        logger.LogWarning("Line {Line} paused ({Count} work orders) because {Machine} faulted",
            message.LineId, running.Count, message.MachineId);
    }
}

public sealed class LineRepairedConsumer(ProductionDbContext db, ILogger<LineRepairedConsumer> logger)
    : IConsumer<MachineRepaired>
{
    public async Task Consume(ConsumeContext<MachineRepaired> context)
    {
        var message = context.Message;
        var down = await db.DownMachines.FindAsync([message.MachineId], context.CancellationToken);
        if (down is not null)
        {
            db.DownMachines.Remove(down);
            await db.SaveChangesAsync(context.CancellationToken);
        }

        if (await db.DownMachines.AnyAsync(d => d.LineId == message.LineId, context.CancellationToken))
        {
            return;
        }

        var paused = await db.WorkOrders
            .Where(w => w.LineId == message.LineId && w.Status == WorkOrderStatus.Paused)
            .ToListAsync(context.CancellationToken);

        foreach (var order in paused)
        {
            order.Status = WorkOrderStatus.Started;
            order.StatusReason = null;
        }

        await db.SaveChangesAsync(context.CancellationToken);
        logger.LogInformation("Line {Line} resumed ({Count} work orders)", message.LineId, paused.Count);
    }
}

public sealed class MaterialsRestockedConsumer(ProductionDbContext db, WorkOrderService workOrders)
    : IConsumer<MaterialsRestocked>
{
    public async Task Consume(ConsumeContext<MaterialsRestocked> context)
    {
        var blocked = await db.WorkOrders
            .Where(w => w.Status == WorkOrderStatus.Blocked)
            .OrderBy(w => w.CreatedAt)
            .ToListAsync(context.CancellationToken);

        foreach (var order in blocked)
        {
            await workOrders.TryStartAsync(order, context.CancellationToken);
        }

        await db.SaveChangesAsync(context.CancellationToken);
    }
}
