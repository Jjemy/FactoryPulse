using Microsoft.EntityFrameworkCore;

namespace FactoryPulse.Maintenance;

public enum MachineStatus
{
    Up,
    Down
}

public enum TicketStatus
{
    Open,
    Closed
}

public sealed class Machine
{
    public string Id { get; set; } = "";
    public string LineId { get; set; } = "";
    public MachineStatus Status { get; set; }
    public int FaultCount { get; set; }
    public DateTime? LastFaultAt { get; set; }
}

public sealed class Ticket
{
    public Guid Id { get; set; }
    public string MachineId { get; set; } = "";
    public string LineId { get; set; } = "";
    public string Reason { get; set; } = "";
    public double Temperature { get; set; }
    public double Vibration { get; set; }
    public TicketStatus Status { get; set; }
    public DateTime OpenedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public string? Technician { get; set; }
    public string? Notes { get; set; }

    public double? DowntimeMinutes => ClosedAt is null ? null : Math.Round((ClosedAt.Value - OpenedAt).TotalMinutes, 1);
}

public sealed class MaintenanceDbContext(DbContextOptions<MaintenanceDbContext> options) : DbContext(options)
{
    public DbSet<Machine> Machines => Set<Machine>();
    public DbSet<Ticket> Tickets => Set<Ticket>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Machine>(e =>
        {
            e.Property(m => m.Id).HasMaxLength(100);
            e.Property(m => m.LineId).HasMaxLength(32);
            e.Property(m => m.Status).HasConversion<string>().HasMaxLength(8);
        });

        modelBuilder.Entity<Ticket>(e =>
        {
            e.Property(t => t.MachineId).HasMaxLength(100);
            e.Property(t => t.LineId).HasMaxLength(32);
            e.Property(t => t.Reason).HasMaxLength(200);
            e.Property(t => t.Status).HasConversion<string>().HasMaxLength(8);
            e.Property(t => t.Technician).HasMaxLength(100);
            e.Property(t => t.Notes).HasMaxLength(1000);
            e.Ignore(t => t.DowntimeMinutes);
            e.HasIndex(t => new { t.MachineId, t.Status });
        });
    }
}
