using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace GasStationSystem.Services;

public class BillingService : IBillingService
{
    private readonly ApplicationDbContext _db;
    private readonly IAuditService _audit;

    public BillingService(ApplicationDbContext db, IAuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    public async Task<string> GenerateInvoiceNumberAsync(DateTime date)
    {
        var dayStart = date.Date;
        var dayEnd = dayStart.AddDays(1);

        // Gapless-within-a-day sequence: count today's invoices so far, +1.
        // Note: under heavy concurrent load this simple count-based approach can race;
        // a production system would use a DB sequence or a serializable transaction.
        var countToday = await _db.Invoices
            .CountAsync(i => i.CreatedAt >= dayStart && i.CreatedAt < dayEnd);

        var sequence = (countToday + 1).ToString("D6");
        return $"INV-{dayStart:yyyyMMdd}-{sequence}";
    }

    public async Task<Invoice> CreateInvoiceAsync(FuelTransaction transaction, string? customerName, PaymentMethod paymentMethod,
        decimal discountAmount, decimal taxRatePercent, string cashierUserId)
    {
        var subtotal = transaction.Quantity * transaction.UnitPrice;
        var taxableAmount = Math.Max(0, subtotal - discountAmount);
        var serviceChargeAmount = transaction.ServiceChargeAmount;
        var taxAmount = transaction.TaxAmount;
        var grandTotal = taxableAmount + serviceChargeAmount + taxAmount;

        var invoiceNumber = await GenerateInvoiceNumberAsync(DateTime.UtcNow);

        var station = await _db.Stations.AsNoTracking().FirstOrDefaultAsync(s => s.Id == transaction.StationId);
        var stationStamp = await _db.DocumentStamps.FirstOrDefaultAsync(s => s.StationId == transaction.StationId && !s.IsTradeOfficeStamp && s.IsActive);
        var stationLayouts = stationStamp is null ? new List<StampDocumentLayout>() : await _db.StampDocumentLayouts.Where(l => l.DocumentStampId == stationStamp.Id && l.DocumentType == "Invoice").ToListAsync();
        var invoice = new Invoice
        {
            InvoiceNumber = invoiceNumber,
            FuelTransactionId = transaction.Id,
            CustomerName = customerName,
            Subtotal = subtotal,
            DiscountAmount = discountAmount,
            TaxRatePercent = taxRatePercent,
            TaxAmount = taxAmount,
            ServiceChargePerLiterSnapshot = transaction.ServiceChargePerLiter,
            ServiceChargeAmount = serviceChargeAmount,
            TaxPerLiterSnapshot = transaction.TaxPerLiter,
            TaxEnabledSnapshot = transaction.TaxEnabledSnapshot,
            TaxCalculationModeSnapshot = transaction.TaxCalculationModeSnapshot,
            TaxConfiguredValueSnapshot = transaction.TaxConfiguredValueSnapshot,
            TaxRatePercentSnapshot = transaction.TaxRatePercentSnapshot,
            ServiceChargeEnabledSnapshot = transaction.ServiceChargeEnabledSnapshot,
            ConfiguredServiceChargePerLiterSnapshot = transaction.ConfiguredServiceChargePerLiterSnapshot,
            GrandTotal = grandTotal,
            PaymentMethodNameSnapshot = transaction.PaymentMethodName,
            PaymentMethodCategorySnapshot = transaction.PaymentMethodCategory,
            PaymentReferenceSnapshot = transaction.PaymentReference,
            PaymentRemarksSnapshot = transaction.PaymentRemarks,
            PaymentStatusSnapshot = transaction.PaymentStatus,
            PaymentMethod = paymentMethod,
            CashierUserId = cashierUserId,
            CreatedAt = DateTime.UtcNow,
            StationStampUrlSnapshot = stationStamp?.ImageUrl,
            StationStampWidthPxSnapshot = stationStamp?.WidthPx,
            StationStampLeftPercentSnapshot = stationStamp?.LeftPercent,
            StationStampTopPercentSnapshot = stationStamp?.TopPercent,
            StationStampLayoutSnapshot = stationStamp is null ? null : JsonSerializer.Serialize(stationLayouts),
            StationNameSnapshot = station?.Name,
            StationAddressSnapshot = station?.Address,
            StationPhoneSnapshot = station?.Phone,
            StationEmailSnapshot = station?.Email,
            Items = new List<InvoiceItem>
            {
                new InvoiceItem
                {
                    Description = transaction.FuelType?.Name ?? "Fuel",
                    Quantity = transaction.Quantity,
                    UnitPrice = transaction.UnitPrice
                }
            }
        };

        _db.Invoices.Add(invoice);
        await _db.SaveChangesAsync();

        await _audit.LogAsync(cashierUserId, "Invoice.Create",
            $"{invoiceNumber} for transaction #{transaction.Id}, grand total {grandTotal:C}, stamp snapshot {invoice.StationStampUrlSnapshot ?? "none"}");

        return invoice;
    }
}
