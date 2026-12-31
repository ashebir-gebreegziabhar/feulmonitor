using System.Text.Json;
using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace GasStationSystem.Services;

/// <summary>
/// Renders the printable invoice/receipt PDF. Extracted from InvoicesController so the
/// website download and the mobile download always produce byte-identical documents.
/// </summary>
public sealed class InvoiceDocumentService : IInvoiceDocumentService
{
    private readonly ApplicationDbContext _db;
    private readonly IReceiptSettingsService _receiptSettings;
    private readonly IWebHostEnvironment _env;

    public InvoiceDocumentService(ApplicationDbContext db, IReceiptSettingsService receiptSettings, IWebHostEnvironment env)
    {
        _db = db;
        _receiptSettings = receiptSettings;
        _env = env;
    }

    public async Task<byte[]?> GeneratePdfAsync(int invoiceId, string? paperSize)
    {
        var invoice = await _db.Invoices
            .Include(i => i.Items)
            .Include(i => i.FuelTransaction).ThenInclude(t => t!.Vehicle).ThenInclude(v => v!.VehicleCategory)
            .Include(i => i.FuelTransaction).ThenInclude(t => t!.Station)
            .Include(i => i.FuelTransaction).ThenInclude(t => t!.FuelType)
            .FirstOrDefaultAsync(i => i.Id == invoiceId);
        if (invoice is null) return null;

        var settings = await _receiptSettings.GetEffectiveSettingsAsync(invoice.FuelTransaction?.StationId);
        paperSize = NormalizePaperSize(paperSize);
        var stampLayout = ReadLayouts(invoice.StationStampLayoutSnapshot).FirstOrDefault(l => l.DocumentType == "Invoice" && l.PaperSize == paperSize)
                          ?? LegacyLayout(invoice.StationStampWidthPxSnapshot, invoice.StationStampLeftPercentSnapshot, invoice.StationStampTopPercentSnapshot, paperSize);
        byte[]? stampBytes = null;
        if (!string.IsNullOrWhiteSpace(invoice.StationStampUrlSnapshot))
        {
            var relative = invoice.StationStampUrlSnapshot.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
            var stampPath = Path.Combine(_env.WebRootPath, relative);
            if (File.Exists(stampPath)) stampBytes = await File.ReadAllBytesAsync(stampPath);
        }

        var cashierName = (await _db.Users.FindAsync(invoice.CashierUserId))?.FullName ?? invoice.CashierUserId;
        byte[]? logoBytes = null;
        if (!string.IsNullOrWhiteSpace(settings.CompanyLogoUrl) && !Uri.TryCreate(settings.CompanyLogoUrl, UriKind.Absolute, out _))
        {
            var logoPath = Path.Combine(_env.WebRootPath, settings.CompanyLogoUrl.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(logoPath)) logoBytes = await File.ReadAllBytesAsync(logoPath);
        }
        QuestPDF.Settings.License = LicenseType.Community;

        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(paperSize == "A5" ? PageSizes.A5 : PageSizes.A4);
                page.Margin(34.0157f);
                page.DefaultTextStyle(x => x.FontFamily("Inter", "Lato").FontSize(Math.Max(settings.FontSizePt, 10)));
                if (stampBytes is not null && stampLayout is not null && (stampLayout.Placement is "Top" or "Both"))
                    page.Header().Column(slot => { slot.Item().PaddingTop((float)(stampLayout.MarginTopMm * 2.83465m)).PaddingLeft((float)(stampLayout.MarginLeftMm * 2.83465m)).PaddingRight((float)(stampLayout.MarginRightMm * 2.83465m)).AlignCenter().Width((float)(stampLayout.WidthMm * 2.83465m)).Height((float)(stampLayout.HeightMm * 2.83465m)).Image(stampBytes).FitArea(); slot.Item().Height((float)(stampLayout.SpacingMm * 2.83465m)); });
                if (stampBytes is not null && stampLayout is not null && (stampLayout.Placement is "Bottom" or "Both"))
                    page.Footer().Column(slot => { slot.Item().Height((float)(stampLayout.SpacingMm * 2.83465m)); slot.Item().PaddingLeft((float)(stampLayout.MarginLeftMm * 2.83465m)).PaddingRight((float)(stampLayout.MarginRightMm * 2.83465m)).PaddingBottom((float)(stampLayout.MarginBottomMm * 2.83465m)).AlignCenter().Width((float)(stampLayout.WidthMm * 2.83465m)).Height((float)(stampLayout.HeightMm * 2.83465m)).Image(stampBytes).FitArea(); });

                page.Content().Column(col =>
                {
                    if (logoBytes is not null) col.Item().AlignCenter().Height(42).Image(logoBytes).FitArea();
                    col.Item().Text(invoice.StationNameSnapshot ?? invoice.FuelTransaction?.Station?.Name ?? settings.CompanyName).FontSize(settings.FontSizePt + 4).Bold();
                    if (!string.IsNullOrWhiteSpace(invoice.StationAddressSnapshot ?? invoice.FuelTransaction?.Station?.Address ?? settings.DisplayAddress)) col.Item().Text(invoice.StationAddressSnapshot ?? invoice.FuelTransaction?.Station?.Address ?? settings.DisplayAddress);
                    if (!string.IsNullOrWhiteSpace(invoice.StationPhoneSnapshot ?? invoice.FuelTransaction?.Station?.Phone ?? settings.DisplayPhone)) col.Item().Text(invoice.StationPhoneSnapshot ?? invoice.FuelTransaction?.Station?.Phone ?? settings.DisplayPhone);
                    if (!string.IsNullOrWhiteSpace(invoice.StationEmailSnapshot ?? invoice.FuelTransaction?.Station?.Email ?? settings.DisplayEmail)) col.Item().Text(invoice.StationEmailSnapshot ?? invoice.FuelTransaction?.Station?.Email ?? settings.DisplayEmail);
                    col.Item().PaddingVertical(8).LineHorizontal(1);

                    col.Item().Text($"Invoice: {invoice.InvoiceNumber}").Bold();
                    col.Item().Text($"Date: {invoice.CreatedAt:yyyy-MM-dd HH:mm}");
                    col.Item().Text($"Station: {invoice.StationNameSnapshot ?? invoice.FuelTransaction?.Station?.Name}");
                    col.Item().Text($"Address: {invoice.StationAddressSnapshot ?? invoice.FuelTransaction?.Station?.Address}");
                    col.Item().Text($"Contact: {invoice.StationPhoneSnapshot ?? invoice.FuelTransaction?.Station?.Phone}");
                    col.Item().Text($"Plate: {invoice.FuelTransaction?.Vehicle?.PlateNumber}");
                    col.Item().Text($"Vehicle category: {invoice.FuelTransaction?.Vehicle?.VehicleCategory?.Name}");
                    col.Item().Text($"Fuel type: {invoice.FuelTransaction?.FuelType?.Name}; quantity: {invoice.FuelTransaction?.Quantity}; unit price: {invoice.FuelTransaction?.UnitPrice:0.00}");
                    if (!string.IsNullOrWhiteSpace(invoice.CustomerName)) col.Item().Text($"Customer: {invoice.CustomerName}");
                    col.Item().PaddingVertical(8).LineHorizontal(1);

                    foreach (var item in invoice.Items)
                    {
                        col.Item().Text($"{item.Description}  x{item.Quantity} @ {item.UnitPrice:0.00} = {item.LineTotal:0.00}");
                    }

                    col.Item().PaddingVertical(8).LineHorizontal(1);
                    col.Item().Text($"Fuel subtotal: {invoice.Subtotal:0.00}");
                    col.Item().Text($"Discount: -{invoice.DiscountAmount:0.00}");
                    var serviceLabel = !invoice.ServiceChargeEnabledSnapshot ? "Service charge (disabled)" : $"Service charge ({invoice.ConfiguredServiceChargePerLiterSnapshot:0.0000}/L)";
                    var taxLabel = !invoice.TaxEnabledSnapshot ? "Tax (disabled)" : invoice.TaxCalculationModeSnapshot == TaxCalculationModes.Percentage ? $"Tax ({invoice.TaxRatePercentSnapshot:0.0000}% of fuel subtotal after discount)" : $"Tax ({invoice.TaxConfiguredValueSnapshot:0.0000}/L)";
                    col.Item().Text($"{serviceLabel}: {invoice.ServiceChargeAmount:0.00}");
                    col.Item().Text($"{taxLabel}: {invoice.TaxAmount:0.00}");
                    col.Item().Text($"Final payable: {invoice.GrandTotal:0.00}").Bold().FontSize(settings.FontSizePt + 2);
                    col.Item().Text($"Payment: {invoice.PaymentMethodNameSnapshot ?? invoice.PaymentMethod.ToString()} ({invoice.PaymentMethodCategorySnapshot ?? "Other"}); status: {invoice.PaymentStatusSnapshot}");
                    if (!string.IsNullOrWhiteSpace(invoice.PaymentReferenceSnapshot)) col.Item().Text($"Payment reference: {invoice.PaymentReferenceSnapshot}");
                    col.Item().Text($"Operator: {cashierName}");
                    col.Item().PaddingTop(18).Text("Authorized cashier signature: ______________________________ Date: ____________");
                    col.Item().PaddingVertical(10).LineHorizontal(1);
                    if (!string.IsNullOrWhiteSpace(settings.ThankYouMessage)) col.Item().Text(settings.ThankYouMessage).Italic();
                    if (!string.IsNullOrWhiteSpace(settings.FooterMessage)) col.Item().Text(settings.FooterMessage).FontSize(settings.FontSizePt - 2);
                });
            });
        });

        return document.GeneratePdf();
    }

    public static string NormalizePaperSize(string? paperSize) =>
        string.Equals(paperSize, "A5", StringComparison.OrdinalIgnoreCase) ? "A5" : "A4";

    private static List<StampDocumentLayout> ReadLayouts(string? json)
    {
        try
        {
            var rows = string.IsNullOrWhiteSpace(json) ? new() : JsonSerializer.Deserialize<List<StampDocumentLayout>>(json) ?? new();
            foreach (var row in rows) row.Alignment = "Center";
            return rows;
        }
        catch (JsonException) { return new(); }
    }

    private static StampDocumentLayout? LegacyLayout(int? width, int? left, int? top, string paper) => width.HasValue
        ? new StampDocumentLayout
        {
            DocumentType = "Invoice", PaperSize = paper, Placement = top <= 40 ? "Top" : "Bottom", Alignment = "Center",
            WidthMm = Math.Clamp(width.Value * 0.2646m, 10m, paper == "A4" ? 186m : 124m), HeightMm = 25
        }
        : null;
}
