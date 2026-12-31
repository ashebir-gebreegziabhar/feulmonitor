using ClosedXML.Excel;
using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services;
using GasStationSystem.Services.Interfaces;
using GasStationSystem.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace GasStationSystem.Controllers;

[Authorize(Roles = "SuperAdministrator,TradeOfficeController,Operator,Auditor")]
public class FinancialMonitoringController : Controller
{
    private readonly ApplicationDbContext _db;
    private readonly IStationScopeService _scope;
    public FinancialMonitoringController(ApplicationDbContext db, IStationScopeService scope) { _db = db; _scope = scope; }

    [HttpGet]
    public async Task<IActionResult> Index(FinancialMonitoringFilterViewModel filter)
    {
        try { return View(await BuildAsync(filter)); }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (ArgumentException ex) { return BadRequest(ex.Message); }
    }

    [HttpGet]
    public async Task<IActionResult> ExportExcel(FinancialMonitoringFilterViewModel filter)
    {
        FinancialMonitoringFilterViewModel model;
        try { model = await BuildAsync(filter); }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (ArgumentException ex) { return BadRequest(ex.Message); }
        using var book = new XLWorkbook();
        var sheet = book.Worksheets.Add("Financial Monitoring");
        string[] headers = { "Station", "Station ID", "Fuel Type", "Liters", "Service charge configured / L (weighted)", "Service charge calculated", "Service charge collected", "Tax mode", "Tax per liter (weighted)", "Tax percentage (weighted)", "Tax calculated", "Tax collected", "Overall collected", "Outstanding", "Transactions" };
        for (var i = 0; i < headers.Length; i++) sheet.Cell(1, i + 1).Value = headers[i];
        sheet.Row(1).Style.Font.Bold = true;
        var row = 2;
        foreach (var item in model.Rows)
        {
            sheet.Cell(row, 1).Value = item.StationName; sheet.Cell(row, 2).Value = item.StationId;
            sheet.Cell(row, 3).Value = item.FuelTypeName; sheet.Cell(row, 4).Value = item.TotalLiters;
            sheet.Cell(row, 5).Value = item.ConfiguredServiceChargePerLiter; sheet.Cell(row, 6).Value = item.CalculatedServiceCharges;
            sheet.Cell(row, 7).Value = item.CollectedServiceCharges; sheet.Cell(row, 8).Value = item.TaxCalculationMode;
            sheet.Cell(row, 9).Value = item.ConfiguredTaxPerLiter;
            sheet.Cell(row, 10).Value = item.ConfiguredTaxRatePercent;
            sheet.Cell(row, 11).Value = item.CalculatedTax; sheet.Cell(row, 12).Value = item.CollectedTax;
            sheet.Cell(row, 13).Value = item.CollectedOverall; sheet.Cell(row, 14).Value = item.OutstandingOverall;
            sheet.Cell(row, 15).Value = item.TransactionCount; row++;
        }
        sheet.Columns().AdjustToContents();
        using var stream = new MemoryStream(); book.SaveAs(stream);
        return File(stream.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"FinancialMonitoring-{model.RangeFromUtc:yyyyMMdd}-{model.RangeToUtcExclusive.AddDays(-1):yyyyMMdd}.xlsx");
    }

    [HttpGet]
    public async Task<IActionResult> ExportPdf(FinancialMonitoringFilterViewModel filter)
    {
        FinancialMonitoringFilterViewModel model;
        try { model = await BuildAsync(filter); }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (ArgumentException ex) { return BadRequest(ex.Message); }
        var document = Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4.Landscape()); page.Margin(20);
            page.DefaultTextStyle(s => s.FontFamily("Inter", "Lato").FontSize(8));
            page.Header().Column(col => { col.Item().Text("Service Charge & Tax Monitoring").FontSize(15).Bold(); col.Item().Text($"{model.RangeFromUtc:yyyy-MM-dd} through {model.RangeToUtcExclusive.AddDays(-1):yyyy-MM-dd} UTC · {model.TransactionStatus}"); });
            page.Content().Table(table =>
            {
                table.ColumnsDefinition(c => { for (var i=0;i<10;i++) c.RelativeColumn(); });
                void H(string text) => table.Cell().Border(1).Background(Colors.Grey.Lighten3).Padding(2).Text(text).Bold();
                H("Station");H("Fuel");H("Liters");H("Service/L");H("Service collected");H("Tax mode/rate");H("Tax collected");H("Tx count");H("Overall collected");H("Outstanding");
                foreach (var r in model.Rows)
                {
                    void C(string text) => table.Cell().Border(1).Padding(2).Text(text);
                    C(r.StationName); C(r.FuelTypeName); C(r.TotalLiters.ToString("N2")); C(r.ConfiguredServiceChargePerLiter.ToString("N4"));
                    C(r.CollectedServiceCharges.ToString("N2")); C(r.TaxCalculationMode == "Percentage" ? $"{r.ConfiguredTaxRatePercent:N4}%" : r.TaxCalculationMode == "Mixed" ? $"Mixed: {r.ConfiguredTaxPerLiter:N4}/L; {r.ConfiguredTaxRatePercent:N4}%" : $"{r.ConfiguredTaxPerLiter:N4}/L");
                    C(r.CollectedTax.ToString("N2")); C(r.TransactionCount.ToString()); C(r.CollectedOverall.ToString("N2")); C(r.OutstandingOverall.ToString("N2"));
                }
            });
            page.Footer().AlignCenter().Text($"Collected service charges: {model.NetworkCollectedServiceCharges:N2} · collected tax: {model.NetworkCollectedTax:N2} · total collected: {model.NetworkCollectedOverall:N2} · outstanding: {model.NetworkOutstandingOverall:N2} · generated {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC");
        }));
        return File(document.GeneratePdf(), "application/pdf", $"FinancialMonitoring-{model.RangeFromUtc:yyyyMMdd}-{model.RangeToUtcExclusive.AddDays(-1):yyyyMMdd}.pdf");
    }

    private async Task<FinancialMonitoringFilterViewModel> BuildAsync(FinancialMonitoringFilterViewModel filter)
    {
        var now = DateTime.UtcNow;
        var today = now.Date;
        filter.Period = (filter.Period ?? "monthly").ToLowerInvariant();
        (filter.RangeFromUtc, filter.RangeToUtcExclusive) = ReportRanges.Resolve(filter.Period, filter.From, filter.To, today);
        if (filter.RangeToUtcExclusive <= filter.RangeFromUtc) throw new ArgumentException("The report end date must be on or after its start date.");
        var status = (filter.TransactionStatus ?? "Eligible").Trim();
        if (!new[] { "Eligible", "Completed", "Pending" }.Contains(status, StringComparer.OrdinalIgnoreCase)) status = "Eligible";
        filter.TransactionStatus = status;

        var visible = await _scope.GetVisibleStationIdsAsync(User);
        if (filter.StationId.HasValue && visible is not null && !visible.Contains(filter.StationId.Value)) throw new UnauthorizedAccessException("Station is outside your assignment.");
        var stations = _db.Stations.AsQueryable(); if (visible is not null) stations = stations.Where(s => visible.Contains(s.Id));
        filter.Stations = await stations.OrderBy(s => s.Name).Select(s => new StationOption(s.Id, s.Name)).ToListAsync();
        filter.FuelTypes = await _db.FuelTypes.OrderBy(f => f.Name).Select(f => new FuelTypeOption(f.Id, f.Name, f.PricePerUnit)).ToListAsync();

        var query = _db.FuelTransactions.AsNoTracking().Include(t => t.Station).Include(t => t.FuelType)
            .Where(t => t.TransactionDate >= filter.RangeFromUtc && t.TransactionDate < filter.RangeToUtcExclusive
                && (t.PaymentStatus == "Completed" || t.PaymentStatus == "Pending"));
        if (visible is not null) query = query.Where(t => visible.Contains(t.StationId));
        if (filter.StationId.HasValue) query = query.Where(t => t.StationId == filter.StationId.Value);
        if (filter.FuelTypeId.HasValue) query = query.Where(t => t.FuelTypeId == filter.FuelTypeId.Value);
        if (status != "Eligible") query = query.Where(t => t.PaymentStatus == status);
        var transactions = await query.OrderBy(t => t.TransactionDate).ToListAsync();
        var grouped = transactions.GroupBy(t => new { t.StationId, StationName = t.Station?.Name ?? "(unknown)", t.FuelTypeId, FuelName = t.FuelType?.Name ?? "(unknown)" });
        filter.Rows = grouped.Select(g => FinancialReportMath.Aggregate(g.Key.StationId, g.Key.StationName, g.Key.FuelTypeId, g.Key.FuelName, g.ToList())).OrderBy(r => r.StationName).ThenBy(r => r.FuelTypeName).ToList();
        var fuelGroups = transactions.GroupBy(t => new { t.FuelTypeId, FuelName = t.FuelType?.Name ?? "(unknown)" });
        filter.ByFuelType = fuelGroups.Select(g => FinancialReportMath.Aggregate(0, "All visible stations", g.Key.FuelTypeId, g.Key.FuelName, g.ToList())).OrderBy(r => r.FuelTypeName).ToList();
        filter.NetworkLiters = filter.Rows.Sum(r => r.TotalLiters);
        filter.NetworkCalculatedServiceCharges = filter.Rows.Sum(r => r.CalculatedServiceCharges);
        filter.NetworkCollectedServiceCharges = filter.Rows.Sum(r => r.CollectedServiceCharges);
        filter.NetworkCalculatedTax = filter.Rows.Sum(r => r.CalculatedTax);
        filter.NetworkCollectedTax = filter.Rows.Sum(r => r.CollectedTax);
        filter.NetworkCollectedOverall = filter.Rows.Sum(r => r.CollectedOverall);
        filter.NetworkOutstandingOverall = filter.Rows.Sum(r => r.OutstandingOverall);
        filter.NetworkTransactionCount = filter.Rows.Sum(r => r.TransactionCount);

        var stepDays = ReportRanges.StepDays(filter.RangeToUtcExclusive - filter.RangeFromUtc);
        for (var day = filter.RangeFromUtc.Date; day < filter.RangeToUtcExclusive; day = day.AddDays(stepDays))
        {
            var next = day.AddDays(stepDays) < filter.RangeToUtcExclusive ? day.AddDays(stepDays) : filter.RangeToUtcExclusive;
            var bucket = transactions.Where(t => t.TransactionDate >= day && t.TransactionDate < next).ToList();
            filter.TrendLabels.Add(stepDays == 1 ? day.ToString("MMM d") : day.ToString("MMM d"));
            filter.TrendServiceCharges.Add(bucket.Where(t => t.PaymentStatus == "Completed").Sum(t => t.ServiceChargeAmount));
            filter.TrendTaxes.Add(bucket.Where(t => t.PaymentStatus == "Completed").Sum(t => t.TaxAmount));
        }
        return filter;
    }


}
