using ClosedXML.Excel;
using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using GasStationSystem.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using System.Security.Claims;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace GasStationSystem.Controllers;

[Authorize(Roles = "SuperAdministrator,Operator")]
public class InvoicesController : Controller
{
    private readonly ApplicationDbContext _db;
    private readonly IStationScopeService _stationScope;
    private readonly IReceiptSettingsService _receiptSettings;
    private readonly IWebHostEnvironment _env;
    private readonly IAuditService _audit;
    private readonly IInvoiceDocumentService _invoiceDocuments;

    public InvoicesController(ApplicationDbContext db, IStationScopeService stationScope, IReceiptSettingsService receiptSettings, IWebHostEnvironment env, IAuditService audit, IInvoiceDocumentService invoiceDocuments)
    {
        _db = db; _stationScope = stationScope; _receiptSettings = receiptSettings; _env = env; _audit = audit; _invoiceDocuments = invoiceDocuments;
    }

    // GET: /Invoices — Billing History: search, filter by date/station/vehicle/customer/cashier/product.
    [HttpGet]
    public async Task<IActionResult> Index(InvoiceFilterViewModel filter)
    {
        var visibleStationIds = await _stationScope.GetVisibleStationIdsAsync(User);

        var query = _db.Invoices
            .Include(i => i.FuelTransaction).ThenInclude(t => t!.Vehicle).ThenInclude(v => v!.VehicleCategory)
            .Include(i => i.FuelTransaction).ThenInclude(t => t!.Station)
            .Include(i => i.FuelTransaction).ThenInclude(t => t!.FuelType)
            .AsQueryable();

        // Restrict to whatever the user can see, then let the station dropdown narrow
        // further within that set (a multi-station admin can still filter to just one).
        if (visibleStationIds is not null) query = query.Where(i => visibleStationIds.Contains(i.FuelTransaction!.StationId));
        if (filter.StationId.HasValue) query = query.Where(i => i.FuelTransaction!.StationId == filter.StationId.Value);
        if (filter.From.HasValue) query = query.Where(i => i.CreatedAt >= filter.From.Value);
        if (filter.To.HasValue) query = query.Where(i => i.CreatedAt <= filter.To.Value);
        if (filter.FuelTypeId.HasValue) query = query.Where(i => i.FuelTransaction!.FuelTypeId == filter.FuelTypeId.Value);
        if (!string.IsNullOrWhiteSpace(filter.PlateSearch)) query = query.Where(i => i.FuelTransaction!.Vehicle!.PlateNumber.Contains(filter.PlateSearch));
        if (!string.IsNullOrWhiteSpace(filter.CustomerSearch)) query = query.Where(i => i.CustomerName != null && i.CustomerName.Contains(filter.CustomerSearch));
        if (!string.IsNullOrWhiteSpace(filter.CashierUserId)) query = query.Where(i => i.CashierUserId == filter.CashierUserId);

        filter.Results = await query.OrderByDescending(i => i.CreatedAt).Take(300).ToListAsync();

        var stationsQuery = _db.Stations.AsQueryable();
        if (visibleStationIds is not null) stationsQuery = stationsQuery.Where(s => visibleStationIds.Contains(s.Id));
        filter.Stations = await stationsQuery.Select(s => new StationOption(s.Id, s.Name)).ToListAsync();
        filter.FuelTypes = await _db.FuelTypes.Select(f => new FuelTypeOption(f.Id, f.Name, f.PricePerUnit)).ToListAsync();

        return View(filter);
    }

    // GET: /Invoices/Print/5 — the customizable printable invoice/receipt.
    [HttpGet]
    public async Task<IActionResult> Print(int id, string paperSize = "A4")
    {
        var invoice = await _db.Invoices
            .Include(i => i.Items)
            .Include(i => i.FuelTransaction).ThenInclude(t => t!.Vehicle).ThenInclude(v => v!.VehicleCategory)
            .Include(i => i.FuelTransaction).ThenInclude(t => t!.Station)
            .Include(i => i.FuelTransaction).ThenInclude(t => t!.FuelType)
            .Include(i => i.FuelTransaction).ThenInclude(t => t!.Pump)
            .FirstOrDefaultAsync(i => i.Id == id);

        if (invoice is null) return NotFound();
        if (!await _stationScope.CanAccessStationAsync(User, invoice.FuelTransaction!.StationId)) return Forbid();
        var settings = await _receiptSettings.GetEffectiveSettingsAsync(invoice.FuelTransaction?.StationId);
        ViewBag.ReceiptSettings = settings;
        ViewBag.CashierName = (await _db.Users.FindAsync(invoice.CashierUserId))?.FullName ?? invoice.CashierUserId;
        await _audit.LogAsync(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system", "Invoice.DocumentPreview", $"Invoice {invoice.InvoiceNumber}; paper {paperSize}; station stamp snapshot {invoice.StationStampUrlSnapshot ?? "none"}.");
        paperSize = NormalizePaperSize(paperSize); ViewBag.PaperSize = paperSize;
        ViewBag.StampLayout = ReadLayouts(invoice.StationStampLayoutSnapshot).FirstOrDefault(l => l.DocumentType == "Invoice" && l.PaperSize == paperSize) ?? LegacyLayout(invoice.StationStampWidthPxSnapshot, invoice.StationStampLeftPercentSnapshot, invoice.StationStampTopPercentSnapshot, paperSize);
        return View(invoice);
    }

    [HttpGet]
    public async Task<IActionResult> ExportPdf(int id, string paperSize = "A4")
    {
        var invoice = await _db.Invoices
            .Include(i => i.Items)
            .Include(i => i.FuelTransaction).ThenInclude(t => t!.Vehicle).ThenInclude(v => v!.VehicleCategory)
            .Include(i => i.FuelTransaction).ThenInclude(t => t!.Station)
            .Include(i => i.FuelTransaction).ThenInclude(t => t!.FuelType)
            .FirstOrDefaultAsync(i => i.Id == id);

        if (invoice is null) return NotFound();
        if (!await _stationScope.CanAccessStationAsync(User, invoice.FuelTransaction!.StationId)) return Forbid();
        paperSize = NormalizePaperSize(paperSize);
        var bytes = await _invoiceDocuments.GeneratePdfAsync(id, paperSize);
        if (bytes is null) return NotFound();
        await _audit.LogAsync(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system", "Invoice.PdfExport", $"Invoice {invoice.InvoiceNumber}; paper {paperSize}; stamp snapshot {invoice.StationStampUrlSnapshot ?? "none"}.");
        return File(bytes, "application/pdf", $"{invoice.InvoiceNumber}-{paperSize}.pdf");
    }

    private static string NormalizePaperSize(string? paperSize) => string.Equals(paperSize, "A5", StringComparison.OrdinalIgnoreCase) ? "A5" : "A4";
    private static List<StampDocumentLayout> ReadLayouts(string? json) { try { var rows = string.IsNullOrWhiteSpace(json) ? new() : JsonSerializer.Deserialize<List<StampDocumentLayout>>(json) ?? new(); foreach (var row in rows) row.Alignment = "Center"; return rows; } catch (JsonException) { return new(); } }
    private static StampDocumentLayout? LegacyLayout(int? width, int? left, int? top, string paper) => width.HasValue ? new StampDocumentLayout { DocumentType = "Invoice", PaperSize = paper, Placement = top <= 40 ? "Top" : "Bottom", Alignment = "Center", WidthMm = Math.Clamp(width.Value * 0.2646m, 10m, paper == "A4" ? 186m : 124m), HeightMm = 25 } : null;

    [HttpGet]
    public async Task<IActionResult> ExportExcel(InvoiceFilterViewModel filter)
    {
        var indexResult = await Index(filter) as ViewResult;
        var model = indexResult?.Model as InvoiceFilterViewModel ?? filter;

        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Billing History");

        string[] headers = { "Invoice #", "Date", "Station", "Plate", "Customer", "Fuel Type", "Qty", "Price /L", "Subtotal", "Discount", "Service /L", "Service Charge", "Tax", "Grand Total", "Payment", "Cashier" };
        for (int i = 0; i < headers.Length; i++) sheet.Cell(1, i + 1).Value = headers[i];
        sheet.Row(1).Style.Font.Bold = true;

        int row = 2;
        foreach (var inv in model.Results)
        {
            sheet.Cell(row, 1).Value = inv.InvoiceNumber;
            sheet.Cell(row, 2).Value = inv.CreatedAt.ToString("yyyy-MM-dd HH:mm");
            sheet.Cell(row, 3).Value = inv.FuelTransaction?.Station?.Name ?? "-";
            sheet.Cell(row, 4).Value = inv.FuelTransaction?.Vehicle?.PlateNumber ?? "-";
            sheet.Cell(row, 5).Value = inv.CustomerName ?? "-";
            sheet.Cell(row, 6).Value = inv.FuelTransaction?.FuelType?.Name ?? "-";
            sheet.Cell(row, 7).Value = inv.FuelTransaction?.Quantity.ToString("0.##") ?? "-";
            sheet.Cell(row, 8).Value = inv.FuelTransaction?.UnitPrice.ToString("0.00") ?? "-";
            sheet.Cell(row, 9).Value = inv.Subtotal.ToString("0.##");
            sheet.Cell(row, 10).Value = inv.DiscountAmount.ToString("0.##");
            sheet.Cell(row, 11).Value = inv.ServiceChargeEnabledSnapshot ? inv.ServiceChargePerLiterSnapshot.ToString("0.0000") : "0.0000";
            sheet.Cell(row, 12).Value = inv.ServiceChargeAmount.ToString("0.##");
            sheet.Cell(row, 13).Value = inv.TaxAmount.ToString("0.##");
            sheet.Cell(row, 14).Value = inv.GrandTotal.ToString("0.##");
            sheet.Cell(row, 15).Value = inv.PaymentMethodNameSnapshot ?? inv.PaymentMethod.ToString();
            sheet.Cell(row, 16).Value = inv.CashierUserId;
            row++;
        }

        sheet.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return File(stream.ToArray(),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"BillingHistory-{DateTime.UtcNow:yyyyMMddHHmm}.xlsx");
    }
}
