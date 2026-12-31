using System.ComponentModel.DataAnnotations;

namespace GasStationSystem.Models;

// Underground Tank Refill Management — a supplier delivery into a station's tank.
public class FuelPurchase
{
    public int Id { get; set; }

    public int TankId { get; set; }
    public Tank? Tank { get; set; }

    public decimal QuantityDelivered { get; set; }

    public decimal CostPerUnit { get; set; }

    [MaxLength(150)]
    public string? SupplierName { get; set; }

    // Snapshot of the tank's level immediately before/after this delivery, so the
    // delivery history is self-documenting even if the tank's live level changes later.
    public decimal PreviousTankLevel { get; set; }
    public decimal NewTankLevel { get; set; }

    [MaxLength(50)]
    public string? DeliveryReferenceNumber { get; set; }

    [MaxLength(300)]
    public string? Remarks { get; set; }

    public DateTime DeliveryDate { get; set; } = DateTime.UtcNow;

    [Required]
    public string RecordedByUserId { get; set; } = string.Empty;

    // Client-supplied idempotency key (mobile app) so a retried delivery cannot be recorded twice.
    [MaxLength(64)]
    public string? ClientRequestId { get; set; }
}

public class InventorySnapshot
{
    public int Id { get; set; }

    public int TankId { get; set; }
    public Tank? Tank { get; set; }

    public decimal RecordedLevel { get; set; }

    public DateTime SnapshotDate { get; set; } = DateTime.UtcNow;
}

// Module 9 — Notifications (delivered live via SignalR, listed here for history/read-state)
public enum NotificationType
{
    OverrideRequested,
    OverrideApproved,
    OverrideRejected,
    LowFuelWarning,
    FuelDeliveryAlert,
    NewUser,
    DailySummary
}

public class Notification
{
    public int Id { get; set; }

    public NotificationType Type { get; set; }

    [Required, MaxLength(300)]
    public string Message { get; set; } = string.Empty;

    // Null = broadcast to all users who should see it (e.g. all Managers for overrides).
    public string? TargetUserId { get; set; }

    public bool IsRead { get; set; } = false;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// Module 11 — Audit Logs. Records are append-only; nothing here is ever deleted or updated.
public class AuditLog
{
    public int Id { get; set; }

    [Required]
    public string UserId { get; set; } = string.Empty;

    [Required, MaxLength(100)]
    public string Action { get; set; } = string.Empty; // e.g. "Login", "FuelTransaction.Create"

    [MaxLength(1000)]
    public string? Details { get; set; }

    [MaxLength(50)]
    public string? IpAddress { get; set; }

    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
}
