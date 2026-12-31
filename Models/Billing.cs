using System.ComponentModel.DataAnnotations;

namespace GasStationSystem.Models;

public enum PaymentMethod
{
    Cash,
    BankTransfer,
    CreditCard,
    DebitCard,
    MobileMoney,
    CorporateAccount,
    FuelCoupon,
    FleetAccount
}

// One invoice per completed refill. Kept as its own entity (rather than folding these
// fields into FuelTransaction) so billing concerns — tax, discount, payment method,
// customer name, invoice numbering — stay separate from the operational refill record.
public class Invoice
{
    public int Id { get; set; }

    [Required, MaxLength(30)]
    public string InvoiceNumber { get; set; } = string.Empty; // e.g. INV-20260727-000001

    public int FuelTransactionId { get; set; }
    public FuelTransaction? FuelTransaction { get; set; }

    [MaxLength(150)]
    public string? CustomerName { get; set; }

    public decimal Subtotal { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal TaxRatePercent { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal ServiceChargePerLiterSnapshot { get; set; }
    public decimal ServiceChargeAmount { get; set; }
    public decimal TaxPerLiterSnapshot { get; set; }
    public bool TaxEnabledSnapshot { get; set; }
    [MaxLength(30)] public string TaxCalculationModeSnapshot { get; set; } = TaxCalculationModes.FixedPerLiter;
    public decimal TaxConfiguredValueSnapshot { get; set; }
    public decimal TaxRatePercentSnapshot { get; set; }
    public bool ServiceChargeEnabledSnapshot { get; set; }
    public decimal ConfiguredServiceChargePerLiterSnapshot { get; set; }
    public decimal GrandTotal { get; set; }
    [MaxLength(100)] public string? PaymentMethodNameSnapshot { get; set; }
    [MaxLength(30)] public string? PaymentMethodCategorySnapshot { get; set; }
    [MaxLength(150)] public string? PaymentReferenceSnapshot { get; set; }
    [MaxLength(500)] public string? PaymentRemarksSnapshot { get; set; }
    [MaxLength(30)] public string PaymentStatusSnapshot { get; set; } = "Completed";

    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;

    [Required]
    public string CashierUserId { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    // Immutable stamp snapshot ensures a later settings change does not alter old receipts.
    [MaxLength(500)] public string? StationStampUrlSnapshot { get; set; }
    public int? StationStampWidthPxSnapshot { get; set; }
    public int? StationStampLeftPercentSnapshot { get; set; }
    public int? StationStampTopPercentSnapshot { get; set; }
    [MaxLength(6000)] public string? StationStampLayoutSnapshot { get; set; }
    [MaxLength(150)] public string? StationNameSnapshot { get; set; }
    [MaxLength(250)] public string? StationAddressSnapshot { get; set; }
    [MaxLength(50)] public string? StationPhoneSnapshot { get; set; }
    [MaxLength(150)] public string? StationEmailSnapshot { get; set; }

    public ICollection<InvoiceItem> Items { get; set; } = new List<InvoiceItem>();
}

// Kept as a separate line-item table (rather than assuming one line per invoice) so a
// future multi-product sale (e.g. fuel + a car wash add-on) can be billed on one invoice.
public class InvoiceItem
{
    public int Id { get; set; }

    public int InvoiceId { get; set; }
    public Invoice? Invoice { get; set; }

    [Required, MaxLength(150)]
    public string Description { get; set; } = string.Empty;

    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineTotal => Quantity * UnitPrice;
}
