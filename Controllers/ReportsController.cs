using ClosedXML.Excel;
using GasStationSystem.Data;
using GasStationSystem.Services.Interfaces;
using GasStationSystem.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace GasStationSystem.Controllers;

[Authorize(Roles = "SuperAdministrator,TradeOfficeController,Auditor")]
public class ReportsController : Controller
{
    private readonly ApplicationDbContext _db;
    private readonly IReportService _reports;
    private readonly IStationScopeService _stationScope;

    public ReportsController(ApplicationDbContext db, IReportService reports, IStationScopeService stationScope)
    {
        _db = db;
        _reports = reports;
        _stationScope = stationScope;
    }

    private async Task<RefillReportFilterViewModel> BuildFilterAsync(RefillReportFilterViewModel filter)
    {
        var visibleStationIds = await _stationScope.GetVisibleStationIdsAsync(User);

        var stationsQuery = _db.Stations.AsQueryable();
        if (visibleStationIds is not null) stationsQuery = stationsQuery.Where(s => visibleStationIds.Contains(s.Id));

        filter.Stations = await stationsQuery.Select(s => new StationOption(s.Id, s.Name)).ToListAsync();
        filter.FuelTypes = await _db.FuelTypes.Select(f => new FuelTypeOption(f.Id, f.Name, f.PricePerUnit)).ToListAsync();

        filter.Rows = await _reports.GetReportAsync(filter, visibleStationIds);
        return filter;
    }

    // GET: /Reports — filterable, exportable, printable refill report (Feature 4).
    [HttpGet]
    public async Task<IActionResult> Index(RefillReportFilterViewModel filter)
    {
        return View(await BuildFilterAsync(filter));
    }

    [HttpGet]
    public async Task<IActionResult> ExportExcel(RefillReportFilterViewModel filter)
    {
        var model = await BuildFilterAsync(filter);

        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Refill Report");

        string[] headers = { "Date/Time", "Plate", "Owner/Dept", "Fuel Type", "Quantity", "Service /L", "Service Charge", "Fuel Cost",
                              "Station", "Despensor", "Status", "Approval Info", "Operator", "Remaining Restriction" };
        for (int i = 0; i < headers.Length; i++) sheet.Cell(1, i + 1).Value = headers[i];
        sheet.Row(1).Style.Font.Bold = true;

        int row = 2;
        foreach (var r in model.Rows)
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
        return File(stream.ToArray(),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"RefillReport-{DateTime.UtcNow:yyyyMMddHHmm}.xlsx");
    }

    [HttpGet]
    public async Task<IActionResult> ExportPdf(RefillReportFilterViewModel filter)
    {
        var model = await BuildFilterAsync(filter);

        QuestPDF.Settings.License = LicenseType.Community;

        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(24);
                page.DefaultTextStyle(x => x.FontFamily("Inter", "Lato").FontSize(10.5f));

                page.Header().Text("Gas Station Refill Report").FontSize(16).Bold();

                page.Content().Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.RelativeColumn(1.3f); // date
                        columns.RelativeColumn(0.9f); // plate
                        columns.RelativeColumn(1.2f); // owner
                        columns.RelativeColumn(0.8f); // fuel
                        columns.RelativeColumn(0.7f); // qty
                        columns.RelativeColumn(0.7f); // service /L
                        columns.RelativeColumn(0.8f); // service charge
                        columns.RelativeColumn(0.8f); // cost
                        columns.RelativeColumn(1f);   // station
                        columns.RelativeColumn(0.6f); // despensor
                        columns.RelativeColumn(1f);   // status
                        columns.RelativeColumn(1.3f); // approval info
                        columns.RelativeColumn(1f);   // operator
                    });

                    void Header(string text) => table.Cell().Border(1).Background(Colors.Grey.Lighten3).Padding(3).Text(text).Bold();
                    Header("Date/Time"); Header("Plate"); Header("Owner/Dept"); Header("Fuel");
                    Header("Qty"); Header("Service /L"); Header("Service charge"); Header("Cost"); Header("Station"); Header("Despensor");
                    Header("Status"); Header("Approval Info"); Header("Operator");

                    foreach (var r in model.Rows)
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
            });
        });

        var pdfBytes = document.GeneratePdf();
        return File(pdfBytes, "application/pdf", $"RefillReport-{DateTime.UtcNow:yyyyMMddHHmm}.pdf");
    }
}
