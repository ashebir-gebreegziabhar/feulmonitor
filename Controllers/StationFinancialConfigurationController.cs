using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using GasStationSystem.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Controllers;

[Authorize(Roles = "SuperAdministrator")]
public class StationFinancialConfigurationController : Controller
{
    private readonly ApplicationDbContext _db;
    private readonly IStationFinancialRuleService _rules;
    private readonly UserManager<ApplicationUser> _users;

    public StationFinancialConfigurationController(ApplicationDbContext db, IStationFinancialRuleService rules, UserManager<ApplicationUser> users)
    { _db = db; _rules = rules; _users = users; }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var input = new StationFinancialRuleInput { EffectiveFromUtc = CurrentUtcMinute() };
        await PopulateAsync(input);
        return View(new StationFinancialConfigurationViewModel { Input = input, RecentRules = await _rules.GetHistoryAsync(null, null) });
    }

    // The effective field is a UTC wall-clock value with minute precision; rendering the
    // page-load time means a form submitted minutes later would otherwise be rejected.
    private static DateTime CurrentUtcMinute() => new(DateTime.UtcNow.Year, DateTime.UtcNow.Month, DateTime.UtcNow.Day,
        DateTime.UtcNow.Hour, DateTime.UtcNow.Minute, 0, DateTimeKind.Utc);

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(StationFinancialRuleInput input)
    {
        if (!TaxCalculationModes.All.Contains(input.TaxCalculationMode, StringComparer.Ordinal)) ModelState.AddModelError(nameof(input.TaxCalculationMode), "Choose a valid tax calculation mode.");
        if (input.TaxCalculationMode == TaxCalculationModes.FixedPerLiter && input.TaxRatePercent != 0) ModelState.AddModelError(nameof(input.TaxRatePercent), "Percentage rate is only used in percentage mode.");
        if (input.TaxCalculationMode == TaxCalculationModes.Percentage && input.TaxPerLiter != 0) ModelState.AddModelError(nameof(input.TaxPerLiter), "Per-liter value is only used in fixed-per-liter mode.");
        if (!ModelState.IsValid)
        {
            input.EffectiveFromUtc = CurrentUtcMinute();
            await PopulateAsync(input);
            return View("Index", new StationFinancialConfigurationViewModel { Input = input, RecentRules = await _rules.GetHistoryAsync(null, null) });
        }
        try
        {
            await _rules.ApplyAsync(input, _users.GetUserId(User)!);
            TempData["Success"] = $"Financial configuration saved for {(input.ApplyToAllStations ? "all active stations" : input.StationIds.Distinct().Count() + " station(s)")} and the selected fuel type. It will apply from the effective UTC date/time.";
            return RedirectToAction(nameof(Index));
        }
        catch (InvalidOperationException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            input.EffectiveFromUtc = CurrentUtcMinute();
            await PopulateAsync(input);
            return View("Index", new StationFinancialConfigurationViewModel { Input = input, RecentRules = await _rules.GetHistoryAsync(null, null) });
        }
    }

    [HttpGet]
    public async Task<IActionResult> History(int? stationId, int? fuelTypeId)
    {
        ViewBag.Stations = await _db.Stations.OrderBy(s => s.Name).Select(s => new StationOption(s.Id, s.Name)).ToListAsync();
        ViewBag.FuelTypes = await _db.FuelTypes.OrderBy(f => f.Name).Select(f => new FuelTypeOption(f.Id, f.Name, f.PricePerUnit)).ToListAsync();
        ViewBag.StationId = stationId;
        ViewBag.FuelTypeId = fuelTypeId;
        return View(await _rules.GetHistoryAsync(stationId, fuelTypeId));
    }

    private async Task PopulateAsync(StationFinancialRuleInput input)
    {
        input.Stations = await _db.Stations.Where(s => s.IsActive).OrderBy(s => s.Name).Select(s => new StationOption(s.Id, s.Name)).ToListAsync();
        input.FuelTypes = await _db.FuelTypes.OrderBy(f => f.Name).Select(f => new FuelTypeOption(f.Id, f.Name, f.PricePerUnit)).ToListAsync();
    }
}
