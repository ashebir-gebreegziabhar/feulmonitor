using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Controllers;

// Feature 3: administrators (and Regional Managers) configure refill thresholds.
[Authorize(Roles = "SuperAdministrator")]
public class ThresholdsController : Controller
{
    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;

    public ThresholdsController(ApplicationDbContext db, UserManager<ApplicationUser> userManager)
    {
        _db = db;
        _userManager = userManager;
    }

    public async Task<IActionResult> Index()
    {
        var thresholds = await _db.RefillThresholds
            .Include(t => t.Vehicle)
            .Include(t => t.Station)
            .Include(t => t.FuelType)
            .OrderByDescending(t => t.CreatedAt)
            .ToListAsync();

        return View(thresholds);
    }

    public async Task<IActionResult> Create()
    {
        return View(new ThresholdFormViewModel
        {
            Vehicles = await _db.Vehicles.Select(v => new VehicleOption(v.Id, v.PlateNumber)).ToListAsync(),
            Stations = await _db.Stations.Select(s => new StationOption(s.Id, s.Name)).ToListAsync(),
            FuelTypes = await _db.FuelTypes.Select(f => new FuelTypeOption(f.Id, f.Name, f.PricePerUnit)).ToListAsync()
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(ThresholdFormViewModel model)
    {
        if (!model.VehicleId.HasValue && string.IsNullOrWhiteSpace(model.VehicleCategory)
            && !model.FuelTypeId.HasValue && !model.StationId.HasValue)
        {
            ModelState.AddModelError(string.Empty, "Select at least one scope (vehicle, category, fuel type, or station) for this rule.");
        }

        if (!ModelState.IsValid)
        {
            model.Vehicles = await _db.Vehicles.Select(v => new VehicleOption(v.Id, v.PlateNumber)).ToListAsync();
            model.Stations = await _db.Stations.Select(s => new StationOption(s.Id, s.Name)).ToListAsync();
            model.FuelTypes = await _db.FuelTypes.Select(f => new FuelTypeOption(f.Id, f.Name, f.PricePerUnit)).ToListAsync();
            return View(model);
        }

        var threshold = new RefillThreshold
        {
            VehicleId = model.VehicleId,
            VehicleCategory = string.IsNullOrWhiteSpace(model.VehicleCategory) ? null : model.VehicleCategory,
            FuelTypeId = model.FuelTypeId,
            StationId = model.StationId,
            MinimumTankLevelAfterRefill = model.MinimumTankLevelAfterRefill,
            MaxQuantityPerRefill = model.MaxQuantityPerRefill,
            CreatedByUserId = _userManager.GetUserId(User)!,
            CreatedAt = DateTime.UtcNow
        };

        _db.RefillThresholds.Add(threshold);
        await _db.SaveChangesAsync();

        TempData["Success"] = "Refill threshold rule created.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var threshold = await _db.RefillThresholds.FindAsync(id);
        if (threshold is null) return NotFound();

        _db.RefillThresholds.Remove(threshold);
        await _db.SaveChangesAsync();

        TempData["Success"] = "Threshold rule removed.";
        return RedirectToAction(nameof(Index));
    }
}
