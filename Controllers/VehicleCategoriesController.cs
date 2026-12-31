using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Controllers;

[Authorize(Roles = "SuperAdministrator")]
public class VehicleCategoriesController : Controller
{
    private readonly ApplicationDbContext _db; private readonly IAuditService _audit; private readonly UserManager<ApplicationUser> _users;
    public VehicleCategoriesController(ApplicationDbContext db, IAuditService audit, UserManager<ApplicationUser> users) { _db=db; _audit=audit; _users=users; }
    public async Task<IActionResult> Index()
    {
        ViewBag.RuleHistory = await _db.VehicleCategoryRuleHistories.OrderByDescending(h => h.ChangedAt).Take(100).ToListAsync();
        return View(await _db.VehicleCategories.OrderBy(c=>c.Name).ToListAsync());
    }
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(int? id, string name, int restrictionDurationHours, string? description)
    {
        name=(name??"").Trim();
        var valid = new[]{24,48,72,168,360,336};
        if(string.IsNullOrWhiteSpace(name) || name.Length>100 || !valid.Contains(restrictionDurationHours)) { TempData["Error"]="Enter a name and choose a supported duration (24, 48, 72, 168, 336, or 360 hours)."; return RedirectToAction(nameof(Index)); }
        if (await _db.VehicleCategories.AnyAsync(c => c.Name.ToLower() == name.ToLower() && c.Id != (id ?? 0))) { TempData["Error"] = "A category with that name already exists."; return RedirectToAction(nameof(Index)); }
        var category = id.HasValue ? await _db.VehicleCategories.FindAsync(id.Value) : null;
        if(id.HasValue && category is null) return NotFound();
        var oldName = category?.Name;
        var oldDescription = category?.Description;
        var oldDuration = category?.RestrictionDurationHours;
        if(category is null) { category=new VehicleCategory(); _db.VehicleCategories.Add(category); }
        category.Name=name; category.Description=string.IsNullOrWhiteSpace(description) ? null : description.Trim(); category.RestrictionDurationHours=restrictionDurationHours;
        var actor = _users.GetUserId(User)!;
        await using var dbTransaction = await _db.Database.BeginTransactionAsync();
        await _db.SaveChangesAsync();
        _db.VehicleCategoryRuleHistories.Add(new VehicleCategoryRuleHistory { VehicleCategoryId=category.Id, CategoryName=name, PreviousDescription=oldDescription, NewDescription=category.Description, PreviousDurationHours=oldDuration, NewDurationHours=restrictionDurationHours, ChangedByUserId=actor, ChangeType=oldDuration.HasValue ? "Updated" : "Created" });
        await _db.SaveChangesAsync();
        await dbTransaction.CommitAsync();
        await _audit.LogAsync(actor, "VehicleCategory.Save", $"{oldName ?? name}: {oldDuration?.ToString() ?? "none"}h -> {restrictionDurationHours}h");
        return RedirectToAction(nameof(Index));
    }
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Toggle(int id) { var c=await _db.VehicleCategories.FindAsync(id); if(c is null)return NotFound(); c.IsActive=!c.IsActive; var actor=_users.GetUserId(User)!; _db.VehicleCategoryRuleHistories.Add(new VehicleCategoryRuleHistory { VehicleCategoryId=c.Id, CategoryName=c.Name, PreviousDescription=c.Description, NewDescription=c.Description, PreviousDurationHours=c.RestrictionDurationHours, NewDurationHours=c.RestrictionDurationHours, ChangedByUserId=actor, ChangeType=c.IsActive?"Activated":"Deactivated" }); await _db.SaveChangesAsync(); await _audit.LogAsync(actor,"VehicleCategory.Toggle",$"{c.Name}, active={c.IsActive}"); return RedirectToAction(nameof(Index)); }
}
