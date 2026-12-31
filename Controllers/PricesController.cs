using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using GasStationSystem.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Controllers;

// Station prices are readable within assigned scope; only the Super Admin changes price history.
[Authorize(Roles = "SuperAdministrator,TradeOfficeController,Operator")]
public class PricesController : Controller
{
    private readonly ApplicationDbContext _db;
    private readonly IStationPriceService _prices;
    private readonly IStationScopeService _stationScope;
    private readonly UserManager<ApplicationUser> _userManager;

    public PricesController(ApplicationDbContext db, IStationPriceService prices, IStationScopeService stationScope, UserManager<ApplicationUser> userManager)
    {
        _db = db;
        _prices = prices;
        _stationScope = stationScope;
        _userManager = userManager;
    }

    // GET: /Prices?stationId=1 — if the user is restricted to exactly one station, jump
    // straight there; otherwise show a picker limited to whatever they can see.
    [HttpGet]
    public async Task<IActionResult> Index(int? stationId)
    {
        var visibleStationIds = await _stationScope.GetVisibleStationIdsAsync(User);

        if (!stationId.HasValue)
        {
            if (visibleStationIds is not null && visibleStationIds.Count == 1)
            {
                return RedirectToAction(nameof(Station), new { stationId = visibleStationIds[0] });
            }

            var stationsQuery = _db.Stations.Where(s => s.IsActive);
            if (visibleStationIds is not null) stationsQuery = stationsQuery.Where(s => visibleStationIds.Contains(s.Id));
            var stations = await stationsQuery.ToListAsync();
            return View("StationPicker", stations);
        }

        return RedirectToAction(nameof(Station), new { stationId = stationId.Value });
    }

    // GET: /Prices/Station?stationId=1 — current price per fuel type for one station.
    [HttpGet]
    public async Task<IActionResult> Station(int stationId)
    {
        if (!await _stationScope.CanAccessStationAsync(User, stationId)) return Forbid();

        var station = await _db.Stations.FindAsync(stationId);
        if (station is null) return NotFound();

        var fuelTypes = await _db.FuelTypes.ToListAsync();
        var rows = new List<CurrentPriceRow>();
        foreach (var ft in fuelTypes)
        {
            var current = await _prices.GetCurrentPriceAsync(stationId, ft.Id);
            rows.Add(new CurrentPriceRow(ft.Id, ft.Name, current));
        }

        return View(new StationPriceViewModel
        {
            StationId = stationId,
            StationName = station.Name,
            CurrentPrices = rows
        });
    }

    // GET: /Prices/Edit?stationId=1&fuelTypeId=2 — set a new price (now or scheduled) + history.
    [HttpGet, Authorize(Roles = "SuperAdministrator")]
    public async Task<IActionResult> Edit(int stationId, int fuelTypeId)
    {
        if (!await _stationScope.CanAccessStationAsync(User, stationId)) return Forbid();

        var station = await _db.Stations.FindAsync(stationId);
        var fuelType = await _db.FuelTypes.FindAsync(fuelTypeId);
        if (station is null || fuelType is null) return NotFound();

        var currentPrice = await _prices.GetCurrentPriceAsync(stationId, fuelTypeId);
        var history = await _prices.GetPriceHistoryAsync(stationId, fuelTypeId);

        return View(new SetPriceViewModel
        {
            StationId = stationId,
            StationName = station.Name,
            FuelTypeId = fuelTypeId,
            FuelTypeName = fuelType.Name,
            CurrentPrice = currentPrice,
            NewPrice = currentPrice,
            EffectiveDate = DateTime.UtcNow,
            History = history
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "SuperAdministrator")]
    public async Task<IActionResult> Edit(SetPriceViewModel model)
    {
        if (!await _stationScope.CanAccessStationAsync(User, model.StationId)) return Forbid();

        if (model.NewPrice <= 0)
        {
            ModelState.AddModelError(nameof(model.NewPrice), "Price must be greater than zero.");
        }

        if (!ModelState.IsValid)
        {
            model.History = await _prices.GetPriceHistoryAsync(model.StationId, model.FuelTypeId);
            return View(model);
        }

        var userId = _userManager.GetUserId(User)!;
        await _prices.SetPriceAsync(model.StationId, model.FuelTypeId, model.NewPrice, model.EffectiveDate, userId);

        TempData["Success"] = model.EffectiveDate > DateTime.UtcNow
            ? $"Price of {model.NewPrice:C} scheduled to take effect {model.EffectiveDate:yyyy-MM-dd HH:mm}."
            : $"Price updated to {model.NewPrice:C}.";

        return RedirectToAction(nameof(Station), new { stationId = model.StationId });
    }
}
