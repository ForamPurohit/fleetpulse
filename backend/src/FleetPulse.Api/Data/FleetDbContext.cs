using FleetPulse.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace FleetPulse.Api.Data;

public class FleetDbContext(DbContextOptions<FleetDbContext> options) : DbContext(options)
{
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<VehiclePosition> Positions => Set<VehiclePosition>();
    public DbSet<Geofence> Geofences => Set<Geofence>();
    public DbSet<Shipment> Shipments => Set<Shipment>();
    public DbSet<Alert> Alerts => Set<Alert>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasPostgresExtension("postgis");

        b.Entity<Vehicle>(e =>
        {
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.LastLocation).HasColumnType("geography (point, 4326)");
            e.HasIndex(x => x.LastLocation).HasMethod("gist");
        });

        b.Entity<VehiclePosition>(e =>
        {
            e.ToTable("vehicle_positions");
            e.Property(x => x.Location).HasColumnType("geography (point, 4326)");
            e.HasIndex(x => new { x.VehicleId, x.RecordedAt });
        });

        b.Entity<Geofence>(e =>
        {
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Area).HasColumnType("geometry (polygon, 4326)");
            e.HasIndex(x => x.Area).HasMethod("gist");
        });

        b.Entity<Shipment>(e =>
        {
            e.HasIndex(x => x.TrackingCode).IsUnique();
            e.Property(x => x.TrackingCode).HasMaxLength(16);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Destination).HasColumnType("geography (point, 4326)");
        });

        b.Entity<Alert>(e =>
        {
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(30);
            e.HasIndex(x => x.At);
        });
    }
}
