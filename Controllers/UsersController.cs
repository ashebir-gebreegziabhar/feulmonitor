using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using GasStationSystem.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Controllers;

// Admin Registration and Management — only the Super Administrator may create,
// modify, or remove station administrators (Station Admin / Assistant Admin accounts).
[Authorize(Roles = "SuperAdministrator")]
public class UsersController : Controller
{
    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IAuditService _audit;

    public UsersController(ApplicationDbContext db, UserManager<ApplicationUser> userManager, IAuditService audit)
    {
        _db = db;
        _userManager = userManager;
        _audit = audit;
    }

    private static string RoleLabel(StationAdminRole role) => role == StationAdminRole.TradeOfficeController ? "Trade Office Controller" : "Station Operator";
    private static string IdentityRoleName(StationAdminRole role) => role == StationAdminRole.TradeOfficeController ? Roles.TradeOfficeController : Roles.Operator;

    // GET: /Users — station-scoped Operator and Trade Office Controller accounts.
    public async Task<IActionResult> Index()
    {
        var stationAdmins = await _userManager.GetUsersInRoleAsync(Roles.StationManager);
        var assistantAdmins = await _userManager.GetUsersInRoleAsync(Roles.Operator);
        var tradeControllers = await _userManager.GetUsersInRoleAsync(Roles.TradeOfficeController);

        var stations = await _db.Stations.ToDictionaryAsync(s => s.Id, s => s.Name);
        var assignments = await _db.AdminStationAssignments.Include(a => a.Station).ToListAsync();

        var rows = new List<AdminListRow>();

        foreach (var (users, label) in new[] { (stationAdmins, "Legacy Station Manager (review role)"), (assistantAdmins, "Station Operator"), (tradeControllers, "Trade Office Controller") })
        {
            foreach (var u in users)
            {
                rows.Add(new AdminListRow
                {
                    UserId = u.Id,
                    FullName = u.FullName,
                    Email = u.Email ?? "-",
                    PhoneNumber = u.PhoneNumber,
                    RoleLabel = label,
                    PrimaryStationName = u.StationId.HasValue && stations.TryGetValue(u.StationId.Value, out var name) ? name : null,
                    AdditionalStationNames = assignments.Where(a => a.UserId == u.Id).Select(a => a.Station?.Name ?? "-").ToList(),
                    IsActive = u.IsActive
                });
            }
        }

        return View(rows.OrderBy(r => r.FullName).ToList());
    }

    // GET: /Users/Create
    public async Task<IActionResult> Create()
    {
        return View(new CreateAdminViewModel
        {
            Stations = await _db.Stations.Where(s => s.IsActive).Select(s => new StationOption(s.Id, s.Name)).ToListAsync()
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateAdminViewModel model)
    {
        // Identity's CreateAsync already validates unique username/email and returns
        // IdentityErrors for duplicates, but checking here first gives a friendlier
        // per-field validation message rather than a generic Identity error.
        if (await _userManager.FindByNameAsync(model.Username) is not null)
        {
            ModelState.AddModelError(nameof(model.Username), "This username is already taken.");
        }
        if (await _userManager.FindByEmailAsync(model.Email) is not null)
        {
            ModelState.AddModelError(nameof(model.Email), "This email address is already registered.");
        }
        if (model.Role != StationAdminRole.StationOperator) ModelState.AddModelError(nameof(model.Role), "Use the dedicated Trade Office Controller workflow for that role.");

        if (!ModelState.IsValid)
        {
            model.Stations = await _db.Stations.Where(s => s.IsActive).Select(s => new StationOption(s.Id, s.Name)).ToListAsync();
            return View(model);
        }

        var user = new ApplicationUser
        {
            UserName = model.Username,
            Email = model.Email,
            PhoneNumber = model.PhoneNumber,
            FullName = model.FullName,
            StationId = model.PrimaryStationId,
            IsActive = true,
            EmailConfirmed = true,
            CreatedAt = DateTime.UtcNow
        };

        var result = await _userManager.CreateAsync(user, model.Password);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors) ModelState.AddModelError(string.Empty, error.Description);
            model.Stations = await _db.Stations.Where(s => s.IsActive).Select(s => new StationOption(s.Id, s.Name)).ToListAsync();
            return View(model);
        }

        await _userManager.AddToRoleAsync(user, Roles.Operator);

        foreach (var stationId in model.AdditionalStationIds.Where(id => id != model.PrimaryStationId))
        {
            _db.AdminStationAssignments.Add(new AdminStationAssignment
            {
                UserId = user.Id,
                StationId = stationId,
                AssignedByUserId = _userManager.GetUserId(User)
            });
        }
        await _db.SaveChangesAsync();

        await _audit.LogAsync(_userManager.GetUserId(User)!, "Admin.Create",
            $"{RoleLabel(model.Role)} '{model.FullName}' ({model.Username}) created, primary station #{model.PrimaryStationId}");

        TempData["Success"] = $"{RoleLabel(model.Role)} account created for {model.FullName}.";
        return RedirectToAction(nameof(Index));
    }

    // GET: /Users/Edit/{id}
    public async Task<IActionResult> Edit(string id)
    {
        var user = await _userManager.FindByIdAsync(id);
        if (user is null) return NotFound();

        var additionalStationIds = await _db.AdminStationAssignments
            .Where(a => a.UserId == id).Select(a => a.StationId).ToListAsync();

        return View(new EditAdminViewModel
        {
            UserId = user.Id,
            FullName = user.FullName,
            Email = user.Email ?? "",
            PhoneNumber = user.PhoneNumber,
            Role = await _userManager.IsInRoleAsync(user, Roles.TradeOfficeController) ? StationAdminRole.TradeOfficeController : StationAdminRole.StationOperator,
            PrimaryStationId = user.StationId,
            AdditionalStationIds = additionalStationIds,
            IsActive = user.IsActive,
            Stations = await _db.Stations.Where(s => s.IsActive).Select(s => new StationOption(s.Id, s.Name)).ToListAsync()
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(EditAdminViewModel model)
    {
        var user = await _userManager.FindByIdAsync(model.UserId);
        if (user is null) return NotFound();

        var existingWithEmail = await _userManager.FindByEmailAsync(model.Email);
        if (existingWithEmail is not null && existingWithEmail.Id != user.Id)
        {
            ModelState.AddModelError(nameof(model.Email), "This email address is already registered to another account.");
        }
        if (!Enum.IsDefined(model.Role)) ModelState.AddModelError(nameof(model.Role), "Select a valid operational role.");

        if (!ModelState.IsValid)
        {
            model.Stations = await _db.Stations.Where(s => s.IsActive).Select(s => new StationOption(s.Id, s.Name)).ToListAsync();
            return View(model);
        }

        user.FullName = model.FullName;
        user.Email = model.Email;
        user.UserName = model.Email; // keep username/email in sync for simplicity
        user.PhoneNumber = model.PhoneNumber;
        user.StationId = model.PrimaryStationId;
        user.IsActive = model.IsActive;

        var updateResult = await _userManager.UpdateAsync(user);
        if (!updateResult.Succeeded)
        {
            foreach (var error in updateResult.Errors) ModelState.AddModelError(string.Empty, error.Description);
            model.Stations = await _db.Stations.Where(s => s.IsActive).Select(s => new StationOption(s.Id, s.Name)).ToListAsync();
            return View(model);
        }

        // Sync role if it changed.
        var relevantRoles = new[] { Roles.StationManager, Roles.Operator, Roles.TradeOfficeController };
        await _userManager.RemoveFromRolesAsync(user, (await _userManager.GetRolesAsync(user)).Where(relevantRoles.Contains));
        await _userManager.AddToRoleAsync(user, IdentityRoleName(model.Role));

        // Sync additional station assignments.
        var existingAssignments = await _db.AdminStationAssignments.Where(a => a.UserId == user.Id).ToListAsync();
        _db.AdminStationAssignments.RemoveRange(existingAssignments);
        foreach (var stationId in model.AdditionalStationIds.Where(id => id != model.PrimaryStationId).Distinct())
        {
            _db.AdminStationAssignments.Add(new AdminStationAssignment
            {
                UserId = user.Id,
                StationId = stationId,
                AssignedByUserId = _userManager.GetUserId(User)
            });
        }
        await _db.SaveChangesAsync();

        await _audit.LogAsync(_userManager.GetUserId(User)!, "Admin.Update",
            $"Updated {RoleLabel(model.Role)} '{model.FullName}', primary station #{model.PrimaryStationId}, active={model.IsActive}");

        TempData["Success"] = "User account updated.";
        return RedirectToAction(nameof(Index));
    }


    [HttpGet]
    public async Task<IActionResult> CreateTradeOfficeController() => View(new CreateTradeOfficeControllerViewModel
    {
        Stations = await _db.Stations.Where(s => s.IsActive).Select(s => new StationOption(s.Id, s.Name)).ToListAsync()
    });

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateTradeOfficeController(CreateTradeOfficeControllerViewModel model)
    {
        if (await _userManager.FindByNameAsync(model.Username) is not null) ModelState.AddModelError(nameof(model.Username), "Username already exists.");
        if (await _userManager.FindByEmailAsync(model.Email) is not null) ModelState.AddModelError(nameof(model.Email), "Email already exists.");
        if (!model.PrimaryStationId.HasValue || !await _db.Stations.AnyAsync(s => s.Id == model.PrimaryStationId && s.IsActive))
            ModelState.AddModelError(nameof(model.PrimaryStationId), "Select an active station to define controller scope.");
        if (!ModelState.IsValid)
        {
            model.Stations = await _db.Stations.Where(s => s.IsActive).Select(s => new StationOption(s.Id, s.Name)).ToListAsync();
            return View(model);
        }
        var user = new ApplicationUser { UserName=model.Username, Email=model.Email, FullName=model.FullName, PhoneNumber=model.PhoneNumber, StationId=model.PrimaryStationId, EmailConfirmed=true, IsActive=true, CreatedAt=DateTime.UtcNow };
        var result = await _userManager.CreateAsync(user, model.Password);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors) ModelState.AddModelError(string.Empty, error.Description);
            model.Stations = await _db.Stations.Where(s => s.IsActive).Select(s => new StationOption(s.Id, s.Name)).ToListAsync();
            return View(model);
        }
        await _userManager.AddToRoleAsync(user, Roles.TradeOfficeController);
        await _audit.LogAsync(_userManager.GetUserId(User)!, "TradeOfficeController.Create", $"{user.FullName}, assigned station #{user.StationId}");
        TempData["Success"] = "Trade Office Controller account created and assigned to its approval station.";
        return RedirectToAction(nameof(Index));
    }

    // GET: /Users/ResetPassword/{id}
    public async Task<IActionResult> ResetPassword(string id)
    {
        var user = await _userManager.FindByIdAsync(id);
        if (user is null) return NotFound();

        return View(new ResetPasswordViewModel { UserId = user.Id, FullName = user.FullName });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model)
    {
        var user = await _userManager.FindByIdAsync(model.UserId);
        if (user is null) return NotFound();

        if (!ModelState.IsValid)
        {
            model.FullName = user.FullName;
            return View(model);
        }

        // Super Admin resets directly (no email/token flow needed for this admin-driven case).
        var token = await _userManager.GeneratePasswordResetTokenAsync(user);
        var result = await _userManager.ResetPasswordAsync(user, token, model.NewPassword);

        if (!result.Succeeded)
        {
            foreach (var error in result.Errors) ModelState.AddModelError(string.Empty, error.Description);
            model.FullName = user.FullName;
            return View(model);
        }

        await _audit.LogAsync(_userManager.GetUserId(User)!, "Admin.ResetPassword", $"Password reset for '{user.FullName}' ({user.Email})");

        TempData["Success"] = $"Password reset for {user.FullName}.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleActive(string id)
    {
        var user = await _userManager.FindByIdAsync(id);
        if (user is null) return NotFound();

        user.IsActive = !user.IsActive;
        await _userManager.UpdateAsync(user);

        await _audit.LogAsync(_userManager.GetUserId(User)!, "Admin.ToggleActive",
            $"{user.FullName} ({user.Email}) is now {(user.IsActive ? "active" : "inactive")}");

        TempData["Success"] = $"{user.FullName} {(user.IsActive ? "activated" : "deactivated")}.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(string id)
    {
        var user = await _userManager.FindByIdAsync(id);
        if (user is null) return NotFound();

        var name = user.FullName;
        var email = user.Email;

        var assignments = await _db.AdminStationAssignments.Where(a => a.UserId == id).ToListAsync();
        _db.AdminStationAssignments.RemoveRange(assignments);
        await _db.SaveChangesAsync();

        var result = await _userManager.DeleteAsync(user);
        if (!result.Succeeded)
        {
            TempData["Error"] = "Could not delete this account. It may still be referenced elsewhere.";
            return RedirectToAction(nameof(Index));
        }

        await _audit.LogAsync(_userManager.GetUserId(User)!, "Admin.Delete", $"Deleted account '{name}' ({email})");

        TempData["Success"] = $"Account for {name} deleted.";
        return RedirectToAction(nameof(Index));
    }
}
