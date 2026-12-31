using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Controllers;

[Authorize(Roles = "SuperAdministrator,Operator")]
public class VehiclesController : Controller
{
    private readonly ApplicationDbContext _db;
    private readonly IAuditService _audit;
    private readonly IStationScopeService _stationScope;
    private readonly IVehicleManagementService _vehicleManagement;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IDataProtector _nationalIdProtector;

    public VehiclesController(ApplicationDbContext db, IAuditService audit, IStationScopeService stationScope, IVehicleManagementService vehicleManagement, UserManager<ApplicationUser> userManager, IDataProtectionProvider protectionProvider)
    {
        _db = db;
        _audit = audit;
        _stationScope = stationScope;
        _vehicleManagement = vehicleManagement;
        _userManager = userManager;
        _nationalIdProtector = protectionProvider.CreateProtector("GasStationSystem.Vehicle.FaydaNumber.v1");
    }

    // The vehicle registry and refill restriction are centralized across stations. Station
    // Operators can browse every registered vehicle; operational fuel actions stay station-scoped.
    public async Task<IActionResult> Index(string? search)
    {
        var query = _db.Vehicles.Include(v => v.FuelType).Include(v => v.VehicleCategory).AsQueryable();

        var visibleStationIds = await _stationScope.GetVisibleStationIdsAsync(User);
        // Operators have read access to the complete centralized vehicle registry.
        if (User.IsInRole(Roles.StationOperator)) visibleStationIds = null;
        if (visibleStationIds is not null)
        {
            var vehicleIdsAtStations = await _db.FuelTransactions
                .Where(t => visibleStationIds.Contains(t.StationId))
                .Select(t => t.VehicleId).Distinct().ToListAsync();
            query = query.Where(v => vehicleIdsAtStations.Contains(v.Id));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(v => v.PlateNumber.Contains(search) || v.OwnerName.Contains(search));
        }

        var vehicles = await query.OrderBy(v => v.PlateNumber).ToListAsync();

        // Feature 1: derive each vehicle's current position in the
        // Authorized -> Refilled -> Restricted -> Override Requested -> Override Approved
        // -> Authorized for Refill -> Refilled Again -> Restricted (Restarted) workflow.
        // This is computed on the fly from transactions/overrides rather than stored,
        // so it can never drift out of sync with the actual restriction engine.
        var statusLabels = new Dictionary<int, string>();
        var now = DateTime.UtcNow;

        foreach (var v in vehicles)
        {
            var lastTransaction = await _db.FuelTransactions
                .Where(t => t.VehicleId == v.Id).OrderByDescending(t => t.TransactionDate).FirstOrDefaultAsync();

            var pendingOverride = await _db.OverrideRequests
                .Where(r => r.VehicleId == v.Id && r.Status == OverrideStatus.Pending)
                .OrderByDescending(r => r.RequestedAt).FirstOrDefaultAsync();

            var activeOverride = await _db.OverrideRequests
                .Where(r => r.VehicleId == v.Id && r.Status == OverrideStatus.Approved && r.ConsumedAt == null)
                .FirstOrDefaultAsync();

            string status;
            if (v.Status != VehicleStatus.Active) status = v.Status.ToString();
            else if (activeOverride is not null) status = "Authorized for Refill (Override)";
            else if (pendingOverride is not null) status = "Override Requested";
            else if (lastTransaction is null) status = "Authorized";
            else if ((v.RestrictionEndsAt ?? lastTransaction.TransactionDate.AddHours(v.CustomRestrictionDurationHours ?? v.VehicleCategory?.RestrictionDurationHours ?? 72)) <= now) status = "Authorized";
            else status = lastTransaction.OverrideRequestId.HasValue ? "Restricted (Restarted After Override)" : $"Restricted until {v.RestrictionEndsAt:yyyy-MM-dd HH:mm} UTC";

            statusLabels[v.Id] = status;
        }
        ViewBag.StatusLabels = statusLabels;

        return View(vehicles);
    }

    public IActionResult Create()
    {
        ViewBag.FuelTypes = _db.FuelTypes.ToList();
        ViewBag.VehicleCategories = _db.VehicleCategories.Where(c => c.IsActive).OrderBy(c => c.Name).ToList();
        return View(new Vehicle());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(Vehicle vehicle)
    {
        AddMaximumFuelLimitValidationError(vehicle.MaximumFuelLimit);
        if (!User.IsInRole(Roles.SuperAdministrator)) vehicle.CustomRestrictionDurationHours = null;
        else if (vehicle.CustomRestrictionDurationHours.HasValue && !new[] { 24, 48, 72, 168, 336, 360 }.Contains(vehicle.CustomRestrictionDurationHours.Value))
            ModelState.AddModelError(nameof(vehicle.CustomRestrictionDurationHours), "Select a supported restriction duration.");
        if (await _db.Vehicles.AnyAsync(v => v.PlateNumber == vehicle.PlateNumber))
        {
            ModelState.AddModelError(nameof(vehicle.PlateNumber), "A vehicle with this plate number is already registered.");
        }

        if (!ModelState.IsValid)
        {
            ViewBag.FuelTypes = _db.FuelTypes.ToList();
            ViewBag.VehicleCategories = _db.VehicleCategories.Where(c => c.IsActive).OrderBy(c => c.Name).ToList();
            return View(vehicle);
        }

        if (!vehicle.VehicleCategoryId.HasValue || !await _db.VehicleCategories.AnyAsync(c => c.Id == vehicle.VehicleCategoryId && c.IsActive))
            ModelState.AddModelError(nameof(vehicle.VehicleCategoryId), "Select an active vehicle category.");
        if (!ModelState.IsValid) { ViewBag.FuelTypes = _db.FuelTypes.ToList(); ViewBag.VehicleCategories = _db.VehicleCategories.Where(c => c.IsActive).OrderBy(c => c.Name).ToList(); return View(vehicle); }

        var faydaPlain = Request.Form["FaydaNumber"].ToString().Trim();
        if (!string.IsNullOrEmpty(faydaPlain) && (faydaPlain.Length < 8 || faydaPlain.Length > 32 || !System.Text.RegularExpressions.Regex.IsMatch(faydaPlain, @"^[A-Za-z0-9-]+$")))
        { ModelState.AddModelError("FaydaNumber", "Enter a valid Fayda/National ID (8–32 letters, digits, or hyphens)."); ViewBag.FuelTypes = _db.FuelTypes.ToList(); ViewBag.VehicleCategories = _db.VehicleCategories.Where(c => c.IsActive).OrderBy(c => c.Name).ToList(); return View(vehicle); }
        vehicle.FaydaNumberProtected = string.IsNullOrEmpty(faydaPlain) ? null : _nationalIdProtector.Protect(faydaPlain);
        vehicle.Status = VehicleStatus.Active;
        await _vehicleManagement.RegisterAsync(vehicle, User);

        await _audit.LogAsync(_userManager.GetUserId(User)!, "Vehicle.Register", $"Plate {vehicle.PlateNumber}; Fayda ID recorded: {!string.IsNullOrEmpty(vehicle.FaydaNumberProtected)}");

        TempData["Success"] = $"Vehicle {vehicle.PlateNumber} registered.";
        return RedirectToAction(nameof(Index));
    }

    [Authorize(Roles = Roles.SuperAdministrator)]
    public async Task<IActionResult> Edit(int id)
    {
        var vehicle = await _db.Vehicles.FindAsync(id);
        if (vehicle is null) return NotFound();

        ViewBag.FuelTypes = _db.FuelTypes.ToList();
        ViewBag.VehicleCategories = _db.VehicleCategories.Where(c => c.IsActive).OrderBy(c => c.Name).ToList();
        ViewBag.FaydaNumber = User.IsInRole(Roles.SuperAdministrator) ? (vehicle.FaydaNumberProtected is null ? "" : _nationalIdProtector.Unprotect(vehicle.FaydaNumberProtected)) : null;
        return View(vehicle);
    }

    [HttpPost]
    [Authorize(Roles = Roles.SuperAdministrator)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, Vehicle vehicle)
    {
        AddMaximumFuelLimitValidationError(vehicle.MaximumFuelLimit);
        if (id != vehicle.Id) return BadRequest();
        var existing = await _db.Vehicles.FindAsync(id);
        if (existing is null) return NotFound();
        if (!vehicle.VehicleCategoryId.HasValue || !await _db.VehicleCategories.AnyAsync(c => c.Id == vehicle.VehicleCategoryId && c.IsActive))
            ModelState.AddModelError(nameof(vehicle.VehicleCategoryId), "Select an active vehicle category.");
        if (await _db.Vehicles.AnyAsync(v => v.Id != id && v.PlateNumber == vehicle.PlateNumber))
            ModelState.AddModelError(nameof(vehicle.PlateNumber), "A vehicle with this plate number is already registered.");
        if (!ModelState.IsValid)
        {
            ViewBag.FuelTypes = _db.FuelTypes.ToList();
            ViewBag.VehicleCategories = _db.VehicleCategories.Where(c => c.IsActive).OrderBy(c => c.Name).ToList();
            ViewBag.FaydaNumber = User.IsInRole(Roles.SuperAdministrator) ? (existing.FaydaNumberProtected is null ? "" : _nationalIdProtector.Unprotect(existing.FaydaNumberProtected)) : null;
            return View(vehicle);
        }

        // Update only editable registry properties. Restriction timestamps are server-owned.
        var faydaPlain = Request.Form["FaydaNumber"].ToString().Trim();
        if (!string.IsNullOrEmpty(faydaPlain) && (faydaPlain.Length < 8 || faydaPlain.Length > 32 || !System.Text.RegularExpressions.Regex.IsMatch(faydaPlain, @"^[A-Za-z0-9-]+$"))) ModelState.AddModelError("FaydaNumber", "Enter a valid Fayda/National ID.");
        if (!ModelState.IsValid)
        {
            ViewBag.FuelTypes = _db.FuelTypes.ToList(); ViewBag.VehicleCategories = _db.VehicleCategories.Where(c => c.IsActive).OrderBy(c => c.Name).ToList();
            ViewBag.FaydaNumber = User.IsInRole(Roles.SuperAdministrator) ? (existing.FaydaNumberProtected is null ? "" : _nationalIdProtector.Unprotect(existing.FaydaNumberProtected)) : null;
            return View(vehicle);
        }
        existing.PlateNumber = vehicle.PlateNumber.Trim().ToUpperInvariant();
        existing.OwnerName = vehicle.OwnerName;
        if (!string.IsNullOrEmpty(faydaPlain))
        {
            if (User.IsInRole(Roles.SuperAdministrator)) existing.FaydaNumberProtected = _nationalIdProtector.Protect(faydaPlain);
            else return Forbid();
        }
        else if (Request.Form.ContainsKey("FaydaNumber") && (User.IsInRole(Roles.SuperAdministrator))) existing.FaydaNumberProtected = null;
        existing.Organization = vehicle.Organization;
        existing.VehicleType = vehicle.VehicleType;
        existing.FuelTypeId = vehicle.FuelTypeId;
        existing.VehicleCategoryId = vehicle.VehicleCategoryId;
        // Per-vehicle duration policy is intentionally not editable through the general edit form.
        existing.MaximumFuelLimit = vehicle.MaximumFuelLimit;

        existing.Status = vehicle.Status;
        existing.QrCodeValue = vehicle.QrCodeValue;
        await _vehicleManagement.UpdateAsync(existing, User);

        await _audit.LogAsync(_userManager.GetUserId(User)!, "Vehicle.Update", $"Plate {vehicle.PlateNumber}; category #{vehicle.VehicleCategoryId}");

        TempData["Success"] = "Vehicle updated.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [Authorize(Roles = Roles.SuperAdministrator)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Disable(int id)
    {
        var vehicle = await _db.Vehicles.FindAsync(id);
        if (vehicle is null) return NotFound();

        await _vehicleManagement.DisableAsync(vehicle, User);

        await _audit.LogAsync(_userManager.GetUserId(User)!, "Vehicle.Disable", $"Plate {vehicle.PlateNumber}");

        TempData["Success"] = $"Vehicle {vehicle.PlateNumber} disabled.";
        return RedirectToAction(nameof(Index));
    }

    private void AddMaximumFuelLimitValidationError(decimal maximumFuelLimit)
    {
        var key = nameof(Vehicle.MaximumFuelLimit);
        var hasFieldErrors = ModelState.TryGetValue(key, out var fieldState) && fieldState.Errors.Count > 0;
        if (maximumFuelLimit >= 0.01m && !hasFieldErrors) return;
        if (fieldState?.Errors.Any(error => error.ErrorMessage == Vehicle.MaximumFuelLimitValidationMessage) == true) return;
        ModelState.AddModelError(key, Vehicle.MaximumFuelLimitValidationMessage);
    }
}
