using Microsoft.EntityFrameworkCore;

namespace FactoryPulse.Inventory;

public sealed class Material
{
    public string Sku { get; set; } = "";
    public string Name { get; set; } = "";
    public string Unit { get; set; } = "";
    public double OnHand { get; set; }
    public double Reserved { get; set; }
    public double Minimum { get; set; }

    public double Available => OnHand - Reserved;
    public bool IsLowStock => OnHand <= Minimum;
}

public enum ReservationStatus
{
    Reserved,
    Consumed
}

public sealed class Reservation
{
    public Guid Id { get; set; }
    public Guid WorkOrderId { get; set; }
    public string Sku { get; set; } = "";
    public double Quantity { get; set; }
    public ReservationStatus Status { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class InventoryDbContext(DbContextOptions<InventoryDbContext> options) : DbContext(options)
{
    public DbSet<Material> Materials => Set<Material>();
    public DbSet<Reservation> Reservations => Set<Reservation>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Material>(e =>
        {
            e.HasKey(m => m.Sku);
            e.Property(m => m.Sku).HasMaxLength(32);
            e.Property(m => m.Name).HasMaxLength(100);
            e.Property(m => m.Unit).HasMaxLength(16);
            e.Ignore(m => m.Available);
            e.Ignore(m => m.IsLowStock);
            e.HasData(
                new Material { Sku = "PLASTIC-KG", Name = "PET plastic granules", Unit = "kg", OnHand = 50, Minimum = 10 },
                new Material { Sku = "GLASS-KG", Name = "Glass batch", Unit = "kg", OnHand = 100, Minimum = 25 },
                new Material { Sku = "CAP", Name = "Bottle cap", Unit = "pcs", OnHand = 3000, Minimum = 500 },
                new Material { Sku = "LID", Name = "Jar lid", Unit = "pcs", OnHand = 1000, Minimum = 200 },
                new Material { Sku = "LABEL", Name = "Printed label", Unit = "pcs", OnHand = 4000, Minimum = 800 });
        });

        modelBuilder.Entity<Reservation>(e =>
        {
            e.Property(r => r.Sku).HasMaxLength(32);
            e.Property(r => r.Status).HasConversion<string>().HasMaxLength(16);
            e.HasIndex(r => r.WorkOrderId);
        });
    }
}
