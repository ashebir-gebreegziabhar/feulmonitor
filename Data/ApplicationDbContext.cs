using GasStationSystem.Models;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Data;

public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
        : base(options)
    {
    }

    public DbSet<Station> Stations => Set<Station>();
    public DbSet<Pump> Pumps => Set<Pump>();
    public DbSet<Tank> Tanks => Set<Tank>();
    public DbSet<FuelType> FuelTypes => Set<FuelType>();
    public DbSet<FuelChargeRule> FuelChargeRules => Set<FuelChargeRule>();
    public DbSet<StationFinancialRule> StationFinancialRules => Set<StationFinancialRule>();
    public DbSet<ConfiguredPaymentMethod> ConfiguredPaymentMethods => Set<ConfiguredPaymentMethod>();

    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<VehicleCategory> VehicleCategories => Set<VehicleCategory>();
    public DbSet<VehicleCategoryRuleHistory> VehicleCategoryRuleHistories => Set<VehicleCategoryRuleHistory>();
    public DbSet<Driver> Drivers => Set<Driver>();

    public DbSet<FuelTransaction> FuelTransactions => Set<FuelTransaction>();
    public DbSet<OverrideRequest> OverrideRequests => Set<OverrideRequest>();
    public DbSet<OverrideRequestAttachment> OverrideRequestAttachments => Set<OverrideRequestAttachment>();
    public DbSet<BlockedRefillAttempt> BlockedRefillAttempts => Set<BlockedRefillAttempt>();

    public DbSet<StationFuelPrice> StationFuelPrices => Set<StationFuelPrice>();
    public DbSet<RefillThreshold> RefillThresholds => Set<RefillThreshold>();

    public DbSet<FuelPurchase> FuelPurchases => Set<FuelPurchase>();
    public DbSet<InventorySnapshot> InventorySnapshots => Set<InventorySnapshot>();

    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<InvoiceItem> InvoiceItems => Set<InvoiceItem>();
    public DbSet<ReceiptSettings> ReceiptSettings => Set<ReceiptSettings>();
    public DbSet<DocumentStamp> DocumentStamps => Set<DocumentStamp>();
    public DbSet<StampDocumentLayout> StampDocumentLayouts => Set<StampDocumentLayout>();
    public DbSet<LoginAppearanceSettings> LoginAppearanceSettings => Set<LoginAppearanceSettings>();

    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<DailyStationComment> DailyStationComments => Set<DailyStationComment>();
    public DbSet<DailyStationCommentRevision> DailyStationCommentRevisions => Set<DailyStationCommentRevision>();

    public DbSet<AdminStationAssignment> AdminStationAssignments => Set<AdminStationAssignment>();
    public DbSet<VmvConfiguration> VmvConfigurations => Set<VmvConfiguration>();
    public DbSet<MobileUserPermission> MobileUserPermissions => Set<MobileUserPermission>();
    public DbSet<MobileAccessSession> MobileAccessSessions => Set<MobileAccessSession>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<DocumentStamp>().HasOne(s => s.Station).WithMany().HasForeignKey(s => s.StationId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<StampDocumentLayout>().HasIndex(l => new { l.DocumentStampId, l.DocumentType, l.PaperSize }).IsUnique();
        builder.Entity<StampDocumentLayout>().HasOne(l => l.DocumentStamp).WithMany().HasForeignKey(l => l.DocumentStampId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<DocumentStamp>().HasIndex(s => s.StationId).IsUnique().HasFilter("\"StationId\" IS NOT NULL");
        builder.Entity<DocumentStamp>().HasIndex(s => s.IsTradeOfficeStamp).IsUnique().HasFilter("\"IsTradeOfficeStamp\" = TRUE");
        builder.Entity<VehicleCategory>().HasIndex(c => c.Name).IsUnique();
        builder.Entity<OverrideRequest>().HasIndex(r => r.RequestReferenceNumber).IsUnique();
        builder.Entity<OverrideRequest>().HasIndex(r => r.SubmissionToken).IsUnique();
        builder.Entity<OverrideRequestAttachment>().HasIndex(a => a.OverrideRequestId);
        builder.Entity<OverrideRequestAttachment>().HasOne(a => a.OverrideRequest).WithMany(r => r.Attachments).HasForeignKey(a => a.OverrideRequestId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<DailyStationComment>().HasIndex(c => new { c.StationId, c.ReportDate, c.Status });
        builder.Entity<DailyStationComment>().HasOne(c => c.Station).WithMany().HasForeignKey(c => c.StationId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<DailyStationCommentRevision>().HasOne(r => r.DailyStationComment).WithMany(c => c.Revisions).HasForeignKey(r => r.DailyStationCommentId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<FuelChargeRule>().HasIndex(r => r.FuelTypeId).IsUnique();
        builder.Entity<StationFinancialRule>().HasIndex(r => new { r.StationId, r.FuelTypeId, r.EffectiveFromUtc }).IsUnique();
        builder.Entity<StationFinancialRule>().HasOne(r => r.Station).WithMany().HasForeignKey(r => r.StationId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<StationFinancialRule>().HasOne(r => r.FuelType).WithMany().HasForeignKey(r => r.FuelTypeId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<FuelChargeRule>().HasOne(r => r.FuelType).WithMany().HasForeignKey(r => r.FuelTypeId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<ConfiguredPaymentMethod>().HasIndex(p => p.Name).IsUnique();
        builder.Entity<Vehicle>().HasOne(v => v.VehicleCategory).WithMany(c => c.Vehicles).HasForeignKey(v => v.VehicleCategoryId).OnDelete(DeleteBehavior.SetNull);
        builder.Entity<Vehicle>().HasOne<Station>().WithMany().HasForeignKey(v => v.RegisteredAtStationId).OnDelete(DeleteBehavior.SetNull);

        // Plate numbers must be unique across the centralized registry.
        builder.Entity<Vehicle>()
            .HasIndex(v => v.PlateNumber)
            .IsUnique();

        // Speeds up the "last transaction for this vehicle" lookup that powers
        // the 72-hour restriction engine (Module 5) — this query runs on every refill attempt.
        builder.Entity<FuelTransaction>()
            .HasIndex(t => new { t.VehicleId, t.TransactionDate });

        // Mobile retries present the same client key; the unique index makes a duplicate sale impossible.
        builder.Entity<FuelTransaction>()
            .HasIndex(t => t.ClientRequestId)
            .IsUnique()
            .HasFilter("\"ClientRequestId\" IS NOT NULL");

        builder.Entity<FuelPurchase>()
            .HasIndex(p => p.ClientRequestId)
            .IsUnique()
            .HasFilter("\"ClientRequestId\" IS NOT NULL");

        builder.Entity<FuelTransaction>()
            .HasOne(t => t.Vehicle)
            .WithMany(v => v.FuelTransactions)
            .HasForeignKey(t => t.VehicleId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<FuelTransaction>()
            .HasOne(t => t.OverrideRequest)
            .WithMany()
            .HasForeignKey(t => t.OverrideRequestId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<Pump>()
            .HasOne(p => p.Tank)
            .WithMany()
            .HasForeignKey(p => p.TankId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<Driver>()
            .HasOne(d => d.Vehicle)
            .WithMany(v => v.Drivers)
            .HasForeignKey(d => d.VehicleId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<BlockedRefillAttempt>()
            .HasOne(b => b.Vehicle)
            .WithMany()
            .HasForeignKey(b => b.VehicleId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<BlockedRefillAttempt>()
            .HasOne(b => b.Station)
            .WithMany()
            .HasForeignKey(b => b.StationId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<StationFuelPrice>()
            .HasIndex(p => new { p.StationId, p.FuelTypeId, p.EffectiveDate });

        builder.Entity<StationFuelPrice>()
            .HasOne(p => p.Station)
            .WithMany()
            .HasForeignKey(p => p.StationId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<RefillThreshold>()
            .HasOne(t => t.Vehicle)
            .WithMany()
            .HasForeignKey(t => t.VehicleId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<RefillThreshold>()
            .HasOne(t => t.Station)
            .WithMany()
            .HasForeignKey(t => t.StationId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<RefillThreshold>()
            .HasOne(t => t.FuelType)
            .WithMany()
            .HasForeignKey(t => t.FuelTypeId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<ApplicationUser>()
            .HasOne(u => u.Station)
            .WithMany()
            .HasForeignKey(u => u.StationId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.Entity<Station>()
            .HasOne(s => s.Manager)
            .WithMany()
            .HasForeignKey(s => s.ManagerUserId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.Entity<Invoice>()
            .HasIndex(i => i.InvoiceNumber)
            .IsUnique();

        builder.Entity<Invoice>()
            .HasOne(i => i.FuelTransaction)
            .WithMany()
            .HasForeignKey(i => i.FuelTransactionId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<InvoiceItem>()
            .HasOne(ii => ii.Invoice)
            .WithMany(i => i.Items)
            .HasForeignKey(ii => ii.InvoiceId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<FuelPurchase>()
            .HasOne(p => p.Tank)
            .WithMany()
            .HasForeignKey(p => p.TankId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<ReceiptSettings>()
            .HasIndex(r => r.StationId)
            .IsUnique();

        builder.Entity<ReceiptSettings>()
            .HasOne(r => r.Station)
            .WithMany()
            .HasForeignKey(r => r.StationId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<AdminStationAssignment>()
            .HasIndex(a => new { a.UserId, a.StationId })
            .IsUnique();

        builder.Entity<AdminStationAssignment>()
            .HasOne(a => a.User)
            .WithMany()
            .HasForeignKey(a => a.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<AdminStationAssignment>()
            .HasOne(a => a.Station)
            .WithMany()
            .HasForeignKey(a => a.StationId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<MobileUserPermission>().HasIndex(p => new { p.UserId, p.PermissionKey }).IsUnique();
        builder.Entity<MobileUserPermission>().Property(p => p.PermissionKey).HasMaxLength(80);
        builder.Entity<MobileUserPermission>().HasOne(p => p.User).WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<MobileAccessSession>().HasIndex(s => s.TokenHash).IsUnique();
        builder.Entity<MobileAccessSession>().HasIndex(s => new { s.UserId, s.ExpiresAtUtc });
        builder.Entity<MobileAccessSession>().Property(s => s.TokenHash).HasMaxLength(64);
        builder.Entity<MobileAccessSession>().Property(s => s.CreatedFromIp).HasMaxLength(64);
        builder.Entity<MobileAccessSession>().HasOne(s => s.User).WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);

        // VMV configurations are scoped to an optional station and optional fuel type.
        builder.Entity<VmvConfiguration>()
            .HasOne(v => v.Station)
            .WithMany()
            .HasForeignKey(v => v.StationId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.Entity<VmvConfiguration>()
            .HasOne(v => v.FuelType)
            .WithMany()
            .HasForeignKey(v => v.FuelTypeId)
            .OnDelete(DeleteBehavior.SetNull);

        // Geographic coordinates need real precision — not the 2-decimal-place default
        // below (which would round e.g. 9.145621 to 9.15, an error of several kilometers).
        // Precision 9, scale 6 covers the full -180.000000..180.000000 range.
        builder.Entity<Station>().Property(s => s.Latitude).HasPrecision(9, 6);
        builder.Entity<Station>().Property(s => s.Longitude).HasPrecision(9, 6);

        // Decimal precision (avoid PostgreSQL "numeric" default-precision warnings).
        // Latitude/Longitude are explicitly excluded — see above — since this 2-decimal
        // default is meant for currency/quantity fields, not GPS coordinates.
        foreach (var property in builder.Model.GetEntityTypes()
                     .SelectMany(t => t.GetProperties())
                     .Where(p => (p.ClrType == typeof(decimal) || p.ClrType == typeof(decimal?))
                                 && p.Name != nameof(Station.Latitude) && p.Name != nameof(Station.Longitude)))
        {
            property.SetPrecision(18);
            property.SetScale(2);
        }

        // Configuration rates and their immutable sale snapshots retain four
        // decimal places; the migration uses the same PostgreSQL precision.
        builder.Entity<StationFinancialRule>().Property(r => r.ServiceChargePerLiter).HasPrecision(18, 4);
        builder.Entity<StationFinancialRule>().Property(r => r.TaxPerLiter).HasPrecision(18, 4);
        builder.Entity<StationFinancialRule>().Property(r => r.TaxRatePercent).HasPrecision(9, 4);
        builder.Entity<FuelTransaction>().Property(t => t.ServiceChargePerLiter).HasPrecision(18, 4);
        builder.Entity<FuelTransaction>().Property(t => t.TaxPerLiter).HasPrecision(18, 4);
        builder.Entity<FuelTransaction>().Property(t => t.ConfiguredServiceChargePerLiterSnapshot).HasPrecision(18, 4);
        builder.Entity<FuelTransaction>().Property(t => t.TaxConfiguredValueSnapshot).HasPrecision(18, 4);
        builder.Entity<FuelTransaction>().Property(t => t.TaxRatePercentSnapshot).HasPrecision(9, 4);
        builder.Entity<Invoice>().Property(i => i.ConfiguredServiceChargePerLiterSnapshot).HasPrecision(18, 4);
        builder.Entity<Invoice>().Property(i => i.TaxConfiguredValueSnapshot).HasPrecision(18, 4);
        builder.Entity<Invoice>().Property(i => i.TaxRatePercentSnapshot).HasPrecision(9, 4);

        // Npgsql maps DateTime to PostgreSQL's "timestamp with time zone" and refuses to
        // write any value whose Kind isn't Utc. Every DateTime in this app is meant to be
        // UTC (DateTime.UtcNow everywhere in services), but DateTimes bound from HTML
        // date/datetime-local inputs (e.g. scheduled price EffectiveDate, report/audit
        // date filters) come back from model binding with Kind=Unspecified, which throws
        // "Cannot write DateTime with Kind=Unspecified ... only UTC is supported."
        // Rather than fixing that at every individual form/controller (fragile — a new
        // date field anywhere would silently reintroduce the bug), this converter forces
        // Kind=Utc on every DateTime property at the EF Core level, app-wide, once.
        // SpecifyKind only retags the Kind — it does not shift the clock time — which is
        // correct here since nothing in this app does real timezone conversion; every
        // DateTime is already intended to represent UTC wall-clock time.
        var utcConverter = new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime, DateTime>(
            v => v.Kind == DateTimeKind.Utc ? v : DateTime.SpecifyKind(v, DateTimeKind.Utc),
            v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        var nullableUtcConverter = new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime?, DateTime?>(
            v => v.HasValue ? (v.Value.Kind == DateTimeKind.Utc ? v.Value : DateTime.SpecifyKind(v.Value, DateTimeKind.Utc)) : v,
            v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);

        foreach (var property in builder.Model.GetEntityTypes().SelectMany(t => t.GetProperties()))
        {
            if (property.ClrType == typeof(DateTime))
            {
                property.SetValueConverter(utcConverter);
            }
            else if (property.ClrType == typeof(DateTime?))
            {
                property.SetValueConverter(nullableUtcConverter);
            }
        }
    }
}
