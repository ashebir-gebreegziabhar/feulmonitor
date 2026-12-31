using ClosedXML.Excel;
using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services;
using GasStationSystem.Services.Interfaces;
using GasStationSystem.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace GasStationSystem.Controllers.Api;

/// <summary>
/// Refill and financial reports with the same filtering, scoping, and exports as the
/// web reports. Rows come from the shared IReportService, so figures cannot diverge.
/// </summary>
[Route("api/mobile/reports")]
[Authorize(Policy = "MobilePermission:" + Models.MobilePermissionKeys.ReportsView)]
public class MobileReportsController : MobileApiBaseController
{
    private readonly IReportService _reports;

    public MobileReportsController(ApplicationDbContext db, IStationScopeService stationScope, IAuditService audit,
        UserManager<ApplicationUser> users, IReportService reports) : base(db, stationScope, audit, users)
    {
        _reports = reports;
    }

    [HttpGet("refill")]
    public async Task<IActionResult> Refill([FromQuery] string? period, [FromQuery] DateTime? from, [FromQuery] DateTime? to,
        [FromQuery] int? stationId, [FromQuery] int? fuelTypeId, [FromQuery] string? status, [FromQuery] string? plate, [FromQuery] int? take)
    {
        try
        {
            var payload = await BuildRefillAsync(period, from, to, stationId, fuelTypeId, status, plate, take);
            return Ok(payload);
        }
        catch (UnauthorizedAccessException) { return Forbidden(); }
    }

    [HttpGet("refill/export.xlsx")]
    public async Task<IActionResult> RefillExcel([FromQuery] string? period, [FromQuery] DateTime? from, [FromQuery] DateTime? to,
        [FromQuery] int? stationId, [FromQuery] int? fuelTypeId, [FromQuery] string? status, [FromQuery] string? plate)
    {
        RefillReportPayload payload;
        try { payload = await BuildRefillAsync(period, from, to, stationId, fuelTypeId, status, plate, null); }
        catch (UnauthorizedAccessException) { return Forbidden(); }

        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Refill Report");
        string[] headers = { "Date/Time", "Plate", "Owner/Dept", "Fuel Type", "Quantity", "Service /L", "Service Charge", "Fuel Cost",
                              "Station", "Dispenser", "Status", "Approval Info", "Operator", "Remaining Restriction" };
        for (var i = 0; i < headers.Length; i++) sheet.Cell(1, i + 1).Value = headers[i];
        sheet.Row(1).Style.Font.Bold = true;
        var row = 2;
        foreach (var r in payload.Rows)
        {
            sheet.Cell(row, 1).Value = r.EventDateTime.ToString("yyyy-MM-dd HH:mm");
            sheet.Cell(row, 2).Value = r.PlateNumber;
            sheet.Cell(row, 3).Value = r.OwnerOrDepartment;
            sheet.Cell(row, 4).Value = r.FuelType ?? "-";
            sheet.Cell(row, 5).Value = r.QuantityDispensed?.ToString("0.##") ?? "-";
            sheet.Cell(row, 6).Value = r.ServiceChargePerLiter?.ToString("0.0000") ?? "-";
            sheet.Cell(row, 7).Value = r.ServiceChargeAmount?.ToString("0.##") ?? "-";
            sheet.Cell(row, 8).Value = r.FuelCost?.ToString("0.##") ?? "-";
            sheet.Cell(row, 9).Value = r.StationName ?? "-";
            sheet.Cell(row, 10).Value = r.PumpNumber ?? "-";
            sheet.Cell(row, 11).Value = r.Status.ToString();
            sheet.Cell(row, 12).Value = r.ApprovalInfo ?? "-";
            sheet.Cell(row, 13).Value = r.OperatorOrCashier ?? "-";
            sheet.Cell(row, 14).Value = r.RemainingRestrictionDisplay ?? "-";
            row++;
        }
        sheet.Columns().AdjustToContents();
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        await WriteAuditAsync("Reports.RefillExport", $"Excel refill export; {payload.Rows.Count} row(s); mobile.");
        return File(stream.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"RefillReport-{DateTime.UtcNow:yyyyMMddHHmm}.xlsx");
    }

    [HttpGet("refill/export.pdf")]
    public async Task<IActionResult> RefillPdf([FromQuery] string? period, [FromQuery] DateTime? from, [FromQuery] DateTime? to,
        [FromQuery] int? stationId, [FromQuery] int? fuelTypeId, [FromQuery] string? status, [FromQuery] string? plate)
    {
        RefillReportPayload payload;
        try { payload = await BuildRefillAsync(period, from, to, stationId, fuelTypeId, status, plate, null); }
        catch (UnauthorizedAccessException) { return Forbidden(); }

        QuestPDF.Settings.License = LicenseType.Community;
        var document = Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4.Landscape());
            page.Margin(24);
            page.DefaultTextStyle(x => x.FontFamily("Inter", "Lato").FontSize(10.5f));
            page.Header().Text("Gas Station Refill Report").FontSize(16).Bold();
            page.Content().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn(1.3f); columns.RelativeColumn(0.9f); columns.RelativeColumn(1.2f);
                    columns.RelativeColumn(0.8f); columns.RelativeColumn(0.7f); columns.RelativeColumn(0.7f);
                    columns.RelativeColumn(0.8f); columns.RelativeColumn(0.8f); columns.RelativeColumn(1f);
                    columns.RelativeColumn(0.6f); columns.RelativeColumn(1f); columns.RelativeColumn(1.3f);
                    columns.RelativeColumn(1f);
                });
                void Header(string text) => table.Cell().Border(1).Background(Colors.Grey.Lighten3).Padding(3).Text(text).Bold();
                Header("Date/Time"); Header("Plate"); Header("Owner/Dept"); Header("Fuel");
                Header("Qty"); Header("Service /L"); Header("Service charge"); Header("Cost"); Header("Station"); Header("Dispenser");
                Header("Status"); Header("Approval Info"); Header("Operator");
                foreach (var r in payload.Rows)
                {
                    void Cell(string text) => table.Cell().Border(1).Padding(3).Text(text ?? "-");
                    Cell(r.EventDateTime.ToString("yyyy-MM-dd HH:mm"));
                    Cell(r.PlateNumber);
                    Cell(r.OwnerOrDepartment);
                    Cell(r.FuelType ?? "-");
                    Cell(r.QuantityDispensed?.ToString("0.##") ?? "-");
                    Cell(r.ServiceChargePerLiter?.ToString("0.0000") ?? "-");
                    Cell(r.ServiceChargeAmount?.ToString("0.##") ?? "-");
                    Cell(r.FuelCost?.ToString("0.##") ?? "-");
                    Cell(r.StationName ?? "-");
                    Cell(r.PumpNumber ?? "-");
                    Cell(r.Status.ToString());
                    Cell(r.ApprovalInfo ?? "-");
                    Cell(r.OperatorOrCashier ?? "-");
                }
            });
            page.Footer().AlignCenter().Text(x =>
            {
                x.Span("Generated ").FontSize(9.5f);
                x.Span(DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm") + " UTC").FontSize(9.5f);
            });
        }));
        await WriteAuditAsync("Reports.RefillExport", $"PDF refill export; {payload.Rows.Count} row(s); mobile.");
        return File(document.GeneratePdf(), "application/pdf", $"RefillReport-{DateTime.UtcNow:yyyyMMddHHmm}.pdf");
    }

    [HttpGet("financial")]
    public async Task<IActionResult> Financial([FromQuery] string? period, [FromQuery] DateTime? from, [FromQuery] DateTime? to,
        [FromQuery] int? stationId, [FromQuery] int? fuelTypeId, [FromQuery] string? transactionStatus)
    {
        try { return Ok(await BuildFinancialAsync(period, from, to, stationId, fuelTypeId, transactionStatus)); }
        catch (UnauthorizedAccessException) { return Forbidden(); }
        catch (ArgumentException ex) { return BadRequestError(ex.Message); }
    }

    [HttpGet("financial/export.xlsx")]
    public async Task<IActionResult> FinancialExcel([FromQuery] string? period, [FromQuery] DateTime? from, [FromQuery] DateTime? to,
        [FromQuery] int? stationId, [FromQuery] int? fuelTypeId, [FromQuery] string? transactionStatus)
    {
        FinancialPayload payload;
        try { payload = await BuildFinancialAsync(period, from, to, stationId, fuelTypeId, transactionStatus); }
        catch (UnauthorizedAccessException) { return Forbidden(); }
        catch (ArgumentException ex) { return BadRequestError(ex.Message); }

        using var book = new XLWorkbook();
        var sheet = book.Worksheets.Add("Financial Monitoring");
        string[] headers = { "Station", "Station ID", "Fuel Type", "Liters", "Service charge configured / L (weighted)", "Service charge calculated",
            "Service charge collected", "Tax mode", "Tax per liter (weighted)", "Tax percentage (weighted)", "Tax calculated", "Tax collected",
            "Overall collected", "Outstanding", "Transactions" };
        for (var i = 0; i < headers.Length; i++) sheet.Cell(1, i + 1).Value = headers[i];
        sheet.Row(1).Style.Font.Bold = true;
        var row = 2;
        foreach (var item in payload.Rows)
        {
            sheet.Cell(row, 1).Value = item.StationName; sheet.Cell(row, 2).Value = item.StationId;
            sheet.Cell(row, 3).Value = item.FuelTypeName; sheet.Cell(row, 4).Value = item.TotalLiters;
            sheet.Cell(row, 5).Value = item.ConfiguredServiceChargePerLiter; sheet.Cell(row, 6).Value = item.CalculatedServiceCharges;
            sheet.Cell(row, 7).Value = item.CollectedServiceCharges; sheet.Cell(row, 8).Value = item.TaxCalculationMode;
            sheet.Cell(row, 9).Value = item.ConfiguredTaxPerLiter; sheet.Cell(row, 10).Value = item.ConfiguredTaxRatePercent;
            sheet.Cell(row, 11).Value = item.CalculatedTax; sheet.Cell(row, 12).Value = item.CollectedTax;
            sheet.Cell(row, 13).Value = item.CollectedOverall; sheet.Cell(row, 14).Value = item.OutstandingOverall;
            sheet.Cell(row, 15).Value = item.TransactionCount; row++;
        }
        sheet.Columns().AdjustToContents();
        using var stream = new MemoryStream(); book.SaveAs(stream);
        await WriteAuditAsync("Reports.FinancialExport", $"Excel financial export; {payload.Rows.Count} row(s); mobile.");
        return File(stream.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"FinancialMonitoring-{payload.RangeFromUtc:yyyyMMdd}-{payload.RangeToUtcExclusive.AddDays(-1):yyyyMMdd}.xlsx");
    }

    [HttpGet("financial/export.pdf")]
    public async Task<IActionResult> FinancialPdf([FromQuery] string? period, [FromQuery] DateTime? from, [FromQuery] DateTime? to,
        [FromQuery] int? stationId, [FromQuery] int? fuelTypeId, [FromQuery] string? transactionStatus)
    {
        FinancialPayload payload;
        try { payload = await BuildFinancialAsync(period, from, to, stationId, fuelTypeId, transactionStatus); }
        catch (UnauthorizedAccessException) { return Forbidden(); }
        catch (ArgumentException ex) { return BadRequestError(ex.Message); }

        QuestPDF.Settings.License = LicenseType.Community;
        var document = Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4.Landscape()); page.Margin(20);
            page.DefaultTextStyle(s => s.FontFamily("Inter", "Lato").FontSize(8));
            page.Header().Column(col =>
            {
                col.Item().Text("Service Charge & Tax Monitoring").FontSize(15).Bold();
                col.Item().Text($"{payload.RangeFromUtc:yyyy-MM-dd} through {payload.RangeToUtcExclusive.AddDays(-1):yyyy-MM-dd} UTC · {payload.TransactionStatus}");
            });
            page.Content().Table(table =>
            {
                table.ColumnsDefinition(c => { for (var i = 0; i < 10; i++) c.RelativeColumn(); });
                void H(string text) => table.Cell().Border(1).Background(Colors.Grey.Lighten3).Padding(2).Text(text).Bold();
                H("Station"); H("Fuel"); H("Liters"); H("Service/L"); H("Service collected"); H("Tax mode/rate"); H("Tax collected"); H("Tx count"); H("Overall collected"); H("Outstanding");
                foreach (var r in payload.Rows)
                {
                    void C(string text) => table.Cell().Border(1).Padding(2).Text(text);
                    C(r.StationName); C(r.FuelTypeName); C(r.TotalLiters.ToString("N2")); C(r.ConfiguredServiceChargePerLiter.ToString("N4"));
                    C(r.CollectedServiceCharges.ToString("N2"));
                    C(r.TaxCalculationMode == "Percentage" ? $"{r.ConfiguredTaxRatePercent:N4}%" : r.TaxCalculationMode == "Mixed" ? $"Mixed: {r.ConfiguredTaxPerLiter:N4}/L; {r.ConfiguredTaxRatePercent:N4}%" : $"{r.ConfiguredTaxPerLiter:N4}/L");
                    C(r.CollectedTax.ToString("N2")); C(r.TransactionCount.ToString()); C(r.CollectedOverall.ToString("N2")); C(r.OutstandingOverall.ToString("N2"));
                }
            });
            page.Footer().AlignCenter().Text($"Collected service charges: {payload.NetworkCollectedServiceCharges:N2} · collected tax: {payload.NetworkCollectedTax:N2} · total collected: {payload.NetworkCollectedOverall:N2} · outstanding: {payload.NetworkOutstandingOverall:N2} · generated {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC");
        }));
        await WriteAuditAsync("Reports.FinancialExport", $"PDF financial export; {payload.Rows.Count} row(s); mobile.");
        return File(document.GeneratePdf(), "application/pdf",
            $"FinancialMonitoring-{payload.RangeFromUtc:yyyyMMdd}-{payload.RangeToUtcExclusive.AddDays(-1):yyyyMMdd}.pdf");
    }

    private sealed record RefillReportPayload(DateTime FromUtc, DateTime ToUtc, List<RefillReportRow> Rows,
        decimal TotalLiters, decimal TotalFuelCost, decimal TotalServiceCharges, decimal TotalTaxes,
        int SuccessfulCount, int BlockedCount, int OverrideApprovedCount, int OverrideRejectedCount, int PendingApprovalCount,
        List<StationOption> Stations, List<FuelTypeOption> FuelTypes);

    private sealed record FinancialPayload(DateTime RangeFromUtc, DateTime RangeToUtcExclusive, string TransactionStatus,
        List<FinancialMonitoringRow> Rows, List<FinancialMonitoringRow> ByFuelType,
        decimal NetworkLiters, decimal NetworkCalculatedServiceCharges, decimal NetworkCollectedServiceCharges,
        decimal NetworkCalculatedTax, decimal NetworkCollectedTax, decimal NetworkCollectedOverall,
        decimal NetworkOutstandingOverall, int NetworkTransactionCount,
        List<string> TrendLabels, List<decimal> TrendServiceCharges, List<decimal> TrendTaxes);

    private async Task<RefillReportPayload> BuildRefillAsync(string? period, DateTime? from, DateTime? to, int? stationId,
        int? fuelTypeId, string? status, string? plate, int? take)
    {
        var visible = await VisibleStationIdsAsync();
        if (stationId is > 0 && !await CanAccessStationAsync(stationId.Value))
            throw new UnauthorizedAccessException("Station is outside your assignment.");

        RefillReportStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status) && !status.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            if (!Enum.TryParse<RefillReportStatus>(status, true, out var value))
                throw new ArgumentException("Unknown report status.");
            parsedStatus = value;
        }

        DateTime? fromUtc = from?.Date;
        DateTime? toUtc = to.HasValue ? (to.Value.TimeOfDay == TimeSpan.Zero ? to.Value.Date.AddDays(1).AddTicks(-1) : to) : null;
        if (fromUtc.HasValue) fromUtc = DateTime.SpecifyKind(fromUtc.Value, DateTimeKind.Utc);
        if (toUtc.HasValue) toUtc = DateTime.SpecifyKind(toUtc.Value, DateTimeKind.Utc);
        if (fromUtc.HasValue && toUtc.HasValue && toUtc < fromUtc)
            throw new ArgumentException("The report end date must be on or after its start date.");
        _ = period; // Period presets are resolved by the client into explicit dates.

        var filter = new RefillReportFilterViewModel
        {
            From = fromUtc, To = toUtc, StationId = stationId, FuelTypeId = fuelTypeId,
            Status = parsedStatus, PlateSearch = string.IsNullOrWhiteSpace(plate) ? null : plate.Trim()
        };
        var allRows = await _reports.GetReportAsync(filter, visible);
        var rows = allRows.OrderByDescending(r => r.EventDateTime).ToList();
        if (take is > 0) rows = rows.Take(PageSize(take, 500, 5000)).ToList();

        var stationsQuery = Db.Stations.AsQueryable();
        if (visible is not null) stationsQuery = stationsQuery.Where(s => visible.Contains(s.Id));
        var stations = await stationsQuery.OrderBy(s => s.Name).Select(s => new StationOption(s.Id, s.Name)).ToListAsync();
        var fuelTypes = await Db.FuelTypes.OrderBy(f => f.Name).Select(f => new FuelTypeOption(f.Id, f.Name, f.PricePerUnit)).ToListAsync();

        return new RefillReportPayload(
            fromUtc ?? DateTime.UtcNow.AddDays(-30), toUtc ?? DateTime.UtcNow,
            rows,
            rows.Sum(r => r.QuantityDispensed ?? 0m),
            rows.Sum(r => r.FuelCost ?? 0m),
            rows.Sum(r => r.ServiceChargeAmount ?? 0m),
            0m,
            rows.Count(r => r.Status == RefillReportStatus.Successful),
            rows.Count(r => r.Status == RefillReportStatus.Blocked),
            rows.Count(r => r.Status == RefillReportStatus.OverrideApproved),
            rows.Count(r => r.Status == RefillReportStatus.OverrideRejected),
            rows.Count(r => r.Status == RefillReportStatus.PendingApproval),
            stations, fuelTypes);
    }

    private async Task<FinancialPayload> BuildFinancialAsync(string? period, DateTime? from, DateTime? to, int? stationId,
        int? fuelTypeId, string? transactionStatus)
    {
        var today = DateTime.UtcNow.Date;
        var (rangeFrom, rangeToExclusive) = ReportRanges.Resolve(period, from, to, today);
        if (rangeToExclusive <= rangeFrom) throw new ArgumentException("The report end date must be on or after its start date.");
        var status = (transactionStatus ?? "Eligible").Trim();
        if (!new[] { "Eligible", "Completed", "Pending" }.Contains(status, StringComparer.OrdinalIgnoreCase)) status = "Eligible";

        var visible = await VisibleStationIdsAsync();
        if (stationId is > 0 && !await CanAccessStationAsync(stationId.Value))
            throw new UnauthorizedAccessException("Station is outside your assignment.");

        var query = Db.FuelTransactions.AsNoTracking().Include(t => t.Station).Include(t => t.FuelType)
            .Where(t => t.TransactionDate >= rangeFrom && t.TransactionDate < rangeToExclusive
                && (t.PaymentStatus == "Completed" || t.PaymentStatus == "Pending"));
        if (visible is not null) query = query.Where(t => visible.Contains(t.StationId));
        if (stationId is > 0) query = query.Where(t => t.StationId == stationId.Value);
        if (fuelTypeId is > 0) query = query.Where(t => t.FuelTypeId == fuelTypeId.Value);
        if (!status.Equals("Eligible", StringComparison.OrdinalIgnoreCase)) query = query.Where(t => t.PaymentStatus == status);
        var transactions = await query.OrderBy(t => t.TransactionDate).ToListAsync();

        var grouped = transactions.GroupBy(t => new { t.StationId, StationName = t.Station?.Name ?? "(unknown)", t.FuelTypeId, FuelName = t.FuelType?.Name ?? "(unknown)" });
        var rows = grouped.Select(g => FinancialReportMath.Aggregate(g.Key.StationId, g.Key.StationName, g.Key.FuelTypeId, g.Key.FuelName, g.ToList()))
            .OrderBy(r => r.StationName).ThenBy(r => r.FuelTypeName).ToList();
        var byFuel = transactions.GroupBy(t => new { t.FuelTypeId, FuelName = t.FuelType?.Name ?? "(unknown)" })
            .Select(g => FinancialReportMath.Aggregate(0, "All visible stations", g.Key.FuelTypeId, g.Key.FuelName, g.ToList()))
            .OrderBy(r => r.FuelTypeName).ToList();

        var stepDays = ReportRanges.StepDays(rangeToExclusive - rangeFrom);
        var labels = new List<string>();
        var serviceTrend = new List<decimal>();
        var taxTrend = new List<decimal>();
        for (var day = rangeFrom.Date; day < rangeToExclusive; day = day.AddDays(stepDays))
        {
            var next = day.AddDays(stepDays) < rangeToExclusive ? day.AddDays(stepDays) : rangeToExclusive;
            var bucket = transactions.Where(t => t.TransactionDate >= day && t.TransactionDate < next).ToList();
            labels.Add(day.ToString("MMM d"));
            serviceTrend.Add(bucket.Where(t => t.PaymentStatus == "Completed").Sum(t => t.ServiceChargeAmount));
            taxTrend.Add(bucket.Where(t => t.PaymentStatus == "Completed").Sum(t => t.TaxAmount));
        }

        return new FinancialPayload(rangeFrom, rangeToExclusive, status, rows, byFuel,
            rows.Sum(r => r.TotalLiters), rows.Sum(r => r.CalculatedServiceCharges), rows.Sum(r => r.CollectedServiceCharges),
            rows.Sum(r => r.CalculatedTax), rows.Sum(r => r.CollectedTax), rows.Sum(r => r.CollectedOverall),
            rows.Sum(r => r.OutstandingOverall), rows.Sum(r => r.TransactionCount), labels, serviceTrend, taxTrend);
    }
}
