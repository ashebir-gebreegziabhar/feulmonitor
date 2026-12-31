using System.ComponentModel.DataAnnotations;

namespace GasStationSystem.Models;

public class FuelTransaction
{
    public int Id { get; set; }

    public int VehicleId { get; set; }
    public Vehicle? Vehicle { get; set; }

    public int StationId { get; set; }
    public Station? Station { get; set; }

    public int PumpId { get; set; }
    public Pump? Pump { get; set; }

    public int FuelTypeId { get; set; }
    public FuelType? FuelType { get; set; }

    public decimal Quantity { get; set; }

    public decimal UnitPrice { get; set; }

    // Immutable financial rule/payment snapshots for audit and historical reports.
    public decimal ServiceChargePerLiter { get; set; }
    public decimal ServiceChargeAmount { get; set; }
    public decimal TaxPerLiter { get; set; }
    public decimal TaxAmount { get; set; }
    // Immutable station/fuel configuration and tax mode applied to this transaction.
    public int? AppliedStationFinancialRuleId { get; set; }
    public bool ServiceChargeEnabledSnapshot { get; set; }
    public decimal ConfiguredServiceChargePerLiterSnapshot { get; set; }
    public bool TaxEnabledSnapshot { get; set; }
    [MaxLength(30)] public string TaxCalculationModeSnapshot { get; set; } = TaxCalculationModes.FixedPerLiter;
    public decimal TaxConfiguredValueSnapshot { get; set; }
    public decimal TaxRatePercentSnapshot { get; set; }
    public decimal DiscountAmount { get; set; }
    [MaxLength(100)] public string PaymentMethodName { get; set; } = "Cash";
    [MaxLength(30)] public string PaymentMethodCategory { get; set; } = "Cash";
    [MaxLength(150)] public string? PaymentReference { get; set; }
    [MaxLength(500)] public string? PaymentRemarks { get; set; }
    [MaxLength(30)] public string PaymentStatus { get; set; } = "Completed";

    public decimal Total => Math.Max(0m, Quantity * UnitPrice - DiscountAmount) + ServiceChargeAmount + TaxAmount;

    [Required]
    public string OperatorUserId { get; set; } = string.Empty;

    public DateTime TransactionDate { get; set; } = DateTime.UtcNow;

    // Snapshot the restriction plan and window applied to this completed refill.
    public int? AppliedRestrictionDurationHours { get; set; }
    public DateTime? RestrictionStartedAt { get; set; }
    public DateTime? RestrictionEndsAt { get; set; }

    // Set only when this refill happened via an approved override (Module 6).
    public int? OverrideRequestId { get; set; }
    public OverrideRequest? OverrideRequest { get; set; }

    [MaxLength(50)]
    public string ReceiptNumber { get; set; } = string.Empty;

    // Client-supplied idempotency key (mobile app) so a retried sale cannot be recorded twice.
    [MaxLength(64)]
    public string? ClientRequestId { get; set; }
}

public enum OverrideStatus
{
    Pending = 0,
    Approved = 1,
    Rejected = 2,
    Draft = 3,
    Cancelled = 4
}

// Module 6 — Override Approval Workflow.
public class OverrideRequest
{
    public int Id { get; set; }

    [Required, MaxLength(40)] public string RequestReferenceNumber { get; set; } = string.Empty;

    // One-time token issued with each new-request form. A repeated POST of the same form (double click,
    // network retry, back-button resubmit) finds the request it already created instead of creating another.
    public Guid? SubmissionToken { get; set; }

    public int VehicleId { get; set; }
    public Vehicle? Vehicle { get; set; }
    public int? RequestStationId { get; set; }

    [Required]
    public string RequestedByUserId { get; set; } = string.Empty; // Operator

    public string? ReviewedByUserId { get; set; } // Manager/Admin

    [Required, MaxLength(500)]
    public string Reason { get; set; } = string.Empty;

    [MaxLength(5000)]
    public string DetailedJustification { get; set; } = string.Empty;

    public decimal RequestedQuantity { get; set; }

    public DateTime LastRefillDate { get; set; }

    public OverrideStatus Status { get; set; } = OverrideStatus.Pending;

    public DateTime RequestedAt { get; set; } = DateTime.UtcNow;
    public DateTime? SubmittedAt { get; set; }
    public DateTime? RequestedReleaseAt { get; set; }

    public DateTime? ReviewedAt { get; set; }

    [MaxLength(500)]
    public string? ReviewNotes { get; set; }

    // Set the moment the approved override is actually used to complete a refill.
    // Once consumed, the vehicle automatically falls back under the normal 72-hour
    // policy for its NEXT refill — this override never grants a standing exemption.
    public DateTime? ConsumedAt { get; set; }

    public bool IsConsumed => ConsumedAt.HasValue;

    public DateTime? RestrictionStartedAt { get; set; }
    public DateTime? RestrictionEndsAt { get; set; }
    public string? ApprovedByUserId { get; set; }
    [MaxLength(40)] public string? ApprovalReferenceNumber { get; set; }
    [MaxLength(500)] public string? ApprovalStampUrlSnapshot { get; set; }
    [MaxLength(500)] public string? RequestStationStampUrlSnapshot { get; set; }
    public int? RequestStationStampWidthPxSnapshot { get; set; }
    public int? RequestStationStampLeftPercentSnapshot { get; set; }
    public int? RequestStationStampTopPercentSnapshot { get; set; }
    public int? ApprovalStampWidthPxSnapshot { get; set; }
    public int? ApprovalStampLeftPercentSnapshot { get; set; }
    public int? ApprovalStampTopPercentSnapshot { get; set; }
    [MaxLength(6000)] public string? RequestStationStampLayoutSnapshot { get; set; }
    [MaxLength(6000)] public string? ApprovalStampLayoutSnapshot { get; set; }
    [MaxLength(150)] public string? AuthorizationDocumentFileName { get; set; }
    [MaxLength(60)] public string? RegistrationNumberSnapshot { get; set; }
    public ICollection<OverrideRequestAttachment> Attachments { get; set; } = new List<OverrideRequestAttachment>();
}

// Logged every time a refill is denied purely by the 72-hour restriction (no override
// in play). Exists so Customizable Vehicle Refill Reports can show "Blocked" rows even
// when the operator never went on to file an override request.
public class BlockedRefillAttempt
{
    public int Id { get; set; }

    public int VehicleId { get; set; }
    public Vehicle? Vehicle { get; set; }

    // Station is optional: the plate lookup happens before a station is chosen.
    public int? StationId { get; set; }
    public Station? Station { get; set; }

    public DateTime LastRefillDate { get; set; }

    public TimeSpan RemainingRestriction { get; set; }

    public string? AttemptedByUserId { get; set; }

    public DateTime AttemptedAt { get; set; } = DateTime.UtcNow;
}
