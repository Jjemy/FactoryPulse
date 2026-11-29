using Microsoft.EntityFrameworkCore;

namespace FactoryPulse.Production;

public enum WorkOrderStatus
{
    Blocked,
    Started,
    Paused,
    Completed
}

public sealed class WorkOrder
{
    public Guid Id { get; set; }
    public string Product { get; set; } = "";
    public string LineId { get; set; } = "";
    public int Quantity { get; set; }
    public int Produced { get; set; }
    public WorkOrderStatus Status { get; set; }
    public string? StatusReason { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }

    public double ProgressPercent => Quantity == 0 ? 0 : Math.Round(100.0 * Produced / Quantity, 1);
}

/// <summary>A machine that reported a fault and is not repaired yet. While a line has one, the line is paused.</summary>
public sealed class DownMachine
{
    public string MachineId { get; set; } = "";
    public string LineId { get; set; } = "";
    public DateTime Since { get; set; }
}

public sealed class ProductionDbContext(DbContextOptions<ProductionDbContext> options) : DbContext(options)
{
    public DbSet<WorkOrder> WorkOrders => Set<WorkOrder>();
    public DbSet<DownMachine> DownMachines => Set<DownMachine>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<WorkOrder>(e =>
        {
            e.Property(w => w.Product).HasMaxLength(32);
            e.Property(w => w.LineId).HasMaxLength(32);
            e.Property(w => w.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(w => w.StatusReason).HasMaxLength(500);
            e.Ignore(w => w.ProgressPercent);
            e.HasIndex(w => new { w.LineId, w.Status });
        });

        modelBuilder.Entity<DownMachine>(e =>
        {
            e.HasKey(d => d.MachineId);
            e.Property(d => d.MachineId).HasMaxLength(100);
            e.Property(d => d.LineId).HasMaxLength(32);
        });
    }
}
