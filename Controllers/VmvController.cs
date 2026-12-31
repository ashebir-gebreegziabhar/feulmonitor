using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using GasStationSystem.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Controllers;

// VMV Management is exclusively controlled by the Super Administrator.
[Authorize(Roles = "SuperAdministrator")]
public class VmvController : Controller
{
    private readonly ApplicationDbContext _db;
    private readonly IAuditService _audit;
    private readonly UserManager<ApplicationUser> _userManager;

    public VmvController(ApplicationDbContext db, IAuditService audit, UserManager<ApplicationUser> userManager)
    {
        _db = db;
        _audit = audit;
        _userManager = userManager;
    }

    // GET: /Vmv/Index — list all VMV configurations.
    public async Task<IActionResult> Index()
    {
        var configs = await _db.VmvConfigurations
            .Include(v => v.FuelType)
            .Include(v => v.Station)
            .OrderByDescending(v => v.Priority)
            .ThenByDescending(v => v.CreatedAt)
            .ToListAsync();

        return View(configs);
    }

    // GET: /Vmv/Create
    public async Task<IActionResult> Create()
    {
        return View(await BuildFormViewModelAsync(new VmvFormViewModel()));
    }

    // POST: /Vmv/Create
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(VmvFormViewModel model)
    {
        if (!ModelState.IsValid)
            return View(await BuildFormViewModelAsync(model));

        var config = new VmvConfiguration
        {
            Name                   = model.Name.Trim(),
            Description            = string.IsNullOrWhiteSpace(model.Description) ? null : model.Description.Trim(),
            VerificationMethod     = model.VerificationMethod,
            RequireQrCode          = model.RequireQrCode,
            RequireDriverVerification = model.RequireDriverVerification,
            FuelTypeId             = model.FuelTypeId,
            StationId              = model.StationId,
            VehicleCategory        = string.IsNullOrWhiteSpace(model.VehicleCategory) ? null : model.VehicleCategory.Trim(),
            Priority               = model.Priority,
            IsActive               = model.IsActive,
            CreatedByUserId        = _userManager.GetUserId(User)!,
            CreatedAt              = DateTime.UtcNow
        };

        _db.VmvConfigurations.Add(config);
        await _db.SaveChangesAsync();

        await _audit.LogAsync(_userManager.GetUserId(User)!, "Vmv.Create",
            $"VMV configuration '{config.Name}' created (method: {config.VerificationMethod}).");

        TempData["Success"] = $"VMV configuration '{config.Name}' created.";
        return RedirectToAction(nameof(Index));
    }

    // GET: /Vmv/Edit/5
    public async Task<IActionResult> Edit(int id)
    {
        var config = await _db.VmvConfigurations.FindAsync(id);
        if (config is null) return NotFound();

        var model = new VmvFormViewModel
        {
            Id                        = config.Id,
            Name                      = config.Name,
            Description               = config.Description,
            VerificationMethod        = config.VerificationMethod,
            RequireQrCode             = config.RequireQrCode,
            RequireDriverVerification = config.RequireDriverVerification,
            FuelTypeId                = config.FuelTypeId,
            StationId                 = config.StationId,
            VehicleCategory           = config.VehicleCategory,
            Priority                  = config.Priority,
            IsActive                  = config.IsActive
        };

        return View(await BuildFormViewModelAsync(model));
    }

    // POST: /Vmv/Edit/5
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, VmvFormViewModel model)
    {
        if (id != model.Id) return BadRequest();

        if (!ModelState.IsValid)
            return View(await BuildFormViewModelAsync(model));

        var config = await _db.VmvConfigurations.FindAsync(id);
        if (config is null) return NotFound();

        config.Name                      = model.Name.Trim();
        config.Description               = string.IsNullOrWhiteSpace(model.Description) ? null : model.Description.Trim();
        config.VerificationMethod        = model.VerificationMethod;
        config.RequireQrCode             = model.RequireQrCode;
        config.RequireDriverVerification = model.RequireDriverVerification;
        config.FuelTypeId                = model.FuelTypeId;
        config.StationId                 = model.StationId;
        config.VehicleCategory           = string.IsNullOrWhiteSpace(model.VehicleCategory) ? null : model.VehicleCategory.Trim();
        config.Priority                  = model.Priority;
        config.IsActive                  = model.IsActive;
        config.UpdatedAt                 = DateTime.UtcNow;

        await _db.SaveChangesAsync();

        await _audit.LogAsync(_userManager.GetUserId(User)!, "Vmv.Update",
            $"VMV configuration '{config.Name}' (ID {config.Id}) updated.");

        TempData["Success"] = $"VMV configuration '{config.Name}' updated.";
        return RedirectToAction(nameof(Index));
    }

    // POST: /Vmv/ToggleActive/5 — activate or deactivate without deleting.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleActive(int id)
    {
        var config = await _db.VmvConfigurations.FindAsync(id);
        if (config is null) return NotFound();

        config.IsActive  = !config.IsActive;
        config.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        await _audit.LogAsync(_userManager.GetUserId(User)!, "Vmv.ToggleActive",
            $"VMV configuration '{config.Name}' set IsActive = {config.IsActive}.");

        TempData["Success"] = $"VMV configuration '{config.Name}' {(config.IsActive ? "activated" : "deactivated")}.";
        return RedirectToAction(nameof(Index));
    }

    // POST: /Vmv/Delete/5
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var config = await _db.VmvConfigurations.FindAsync(id);
        if (config is null) return NotFound();

        _db.VmvConfigurations.Remove(config);
        await _db.SaveChangesAsync();

        await _audit.LogAsync(_userManager.GetUserId(User)!, "Vmv.Delete",
            $"VMV configuration '{config.Name}' (ID {id}) deleted.");

        TempData["Success"] = $"VMV configuration '{config.Name}' deleted.";
        return RedirectToAction(nameof(Index));
    }

    // Shared helper — populates dropdown lists in the form view model.
    private async Task<VmvFormViewModel> BuildFormViewModelAsync(VmvFormViewModel model)
    {
        model.FuelTypes = await _db.FuelTypes
            .Select(f => new FuelTypeOption(f.Id, f.Name, f.PricePerUnit))
            .ToListAsync();

        model.Stations = await _db.Stations
            .Where(s => s.IsActive)
            .Select(s => new StationOption(s.Id, s.Name))
            .ToListAsync();

        return model;
    }
}
