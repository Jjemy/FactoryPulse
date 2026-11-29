using FactoryPulse.Contracts;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace FactoryPulse.Maintenance;

public sealed record CloseTicketRequest(string Technician, string? Notes);

public static class MaintenanceEndpoints
{
    public static void MapMaintenanceEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/maintenance");

        group.MapGet("/machines", async (MaintenanceDbContext db) =>
            await db.Machines.AsNoTracking().OrderBy(m => m.LineId).ThenBy(m => m.Id).ToListAsync());

        group.MapGet("/tickets", async (TicketStatus? status, MaintenanceDbContext db) =>
        {
            var query = db.Tickets.AsNoTracking();
            if (status is not null)
            {
                query = query.Where(t => t.Status == status);
            }

            return await query.OrderByDescending(t => t.OpenedAt).Take(100).ToListAsync();
        });

        group.MapPost("/tickets/{id:guid}/close", async (Guid id, CloseTicketRequest request, MaintenanceDbContext db, IPublishEndpoint bus) =>
        {
            if (string.IsNullOrWhiteSpace(request.Technician))
            {
                return Results.BadRequest("Technician is required.");
            }

            var ticket = await db.Tickets.FindAsync(id);
            if (ticket is null)
            {
                return Results.NotFound();
            }

            if (ticket.Status == TicketStatus.Closed)
            {
                return Results.Conflict("Ticket is already closed.");
            }

            ticket.Status = TicketStatus.Closed;
            ticket.ClosedAt = DateTime.UtcNow;
            ticket.Technician = request.Technician;
            ticket.Notes = request.Notes;

            if (await db.Machines.FindAsync(ticket.MachineId) is { } machine)
            {
                machine.Status = MachineStatus.Up;
            }

            await db.SaveChangesAsync();
            await bus.Publish(new MachineRepaired(ticket.MachineId, ticket.LineId, ticket.Id, DateTime.UtcNow));
            return Results.Ok(ticket);
        });
    }
}
