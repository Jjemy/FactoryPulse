using FactoryPulse.Contracts;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace FactoryPulse.Maintenance;

/// <summary>Marks the machine Down and opens a repair ticket (one open ticket per machine).</summary>
public sealed class MachineFaultConsumer(MaintenanceDbContext db, ILogger<MachineFaultConsumer> logger)
    : IConsumer<MachineFault>
{
    public async Task Consume(ConsumeContext<MachineFault> context)
    {
        var fault = context.Message;
        var ct = context.CancellationToken;

        var machine = await db.Machines.FindAsync([fault.MachineId], ct);
        if (machine is null)
        {
            machine = new Machine { Id = fault.MachineId, LineId = fault.LineId };
            db.Machines.Add(machine);
        }

        machine.Status = MachineStatus.Down;

        // Telemetry repeats MachineFault while the machine is down; only the first one opens a ticket.
        var hasOpenTicket = await db.Tickets.AnyAsync(t => t.MachineId == fault.MachineId && t.Status == TicketStatus.Open, ct);
        if (!hasOpenTicket)
        {
            machine.FaultCount++;
            machine.LastFaultAt = fault.At;
            var ticket = new Ticket
            {
                Id = Guid.NewGuid(),
                MachineId = fault.MachineId,
                LineId = fault.LineId,
                Reason = fault.Reason,
                Temperature = fault.Temperature,
                Vibration = fault.Vibration,
                Status = TicketStatus.Open,
                OpenedAt = fault.At
            };
            db.Tickets.Add(ticket);
            logger.LogWarning("Ticket {Ticket} opened for {Machine}: {Reason}", ticket.Id, fault.MachineId, fault.Reason);
        }

        await db.SaveChangesAsync(ct);
    }
}
