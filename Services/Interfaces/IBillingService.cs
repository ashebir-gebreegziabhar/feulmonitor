using GasStationSystem.Models;

namespace GasStationSystem.Services.Interfaces;

public interface IBillingService
{
    /// <summary>
    /// Generates the next daily-sequenced invoice number in the format
    /// INV-yyyyMMdd-000001, unique and gapless within a given day.
    /// </summary>
    Task<string> GenerateInvoiceNumberAsync(DateTime date);

    /// <summary>
    /// Creates an Invoice (with a single InvoiceItem describing the fuel line) for a
    /// completed FuelTransaction, computing tax and grand total.
    /// </summary>
    Task<Invoice> CreateInvoiceAsync(FuelTransaction transaction, string? customerName, PaymentMethod paymentMethod,
        decimal discountAmount, decimal taxRatePercent, string cashierUserId);
}
