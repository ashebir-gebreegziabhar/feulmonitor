using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using GasStationSystem.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Controllers;

[Authorize(Roles = Roles.SuperAdministrator)]
public sealed class MobileUsersController : Controller
{
    private static readonly string[] AllowedRoles = { Roles.Operator, Roles.StationManager };
    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly IMobileAccessTokenService _tokens;
    private readonly IAuditService _audit;

    public MobileUsersController(ApplicationDbContext db, UserManager<ApplicationUser> users, IMobileAccessTokenService tokens, IAuditService audit)
    {
        _db = db;
        _users = users;
        _tokens = tokens;
        _audit = audit;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var mobileUsers = await _users.Users.Where(u => u.IsMobileUser).OrderBy(u => u.FullName).ToListAsync();
        var stations = await _db.Stations.ToDictionaryAsync(s => s.Id, s => s.Name);
        var grants = await _db.MobileUserPermissions.ToListAsync();
        var rows = new List<MobileUserRow>();
        foreach (var user in mobileUsers)
        {
            var roles = await _users.GetRolesAsync(user);
            rows.Add(new MobileUserRow
            {
                UserId = user.Id,
                FullName = user.FullName,
                Username = user.UserName ?? string.Empty,
                Email = user.Email ?? string.Empty,
                PhoneNumber = user.PhoneNumber,
                StationId = user.StationId,
                StationName = user.StationId.HasValue && stations.TryGetValue(user.StationId.Value, out var station) ? station : "Unassigned",
                Role = roles.FirstOrDefault() ?? "Unassigned",
                Permissions = grants.Where(p => p.UserId == user.Id).Select(p => p.PermissionKey).Where(p => MobilePermissionKeys.All.Contains(p, StringComparer.Ordinal)).OrderBy(p => p).ToList(),
                IsActive = user.IsActive,
                LastMobileLoginAtUtc = user.LastMobileLoginAtUtc
            });
        }
        return View(new MobileUserDashboardViewModel
        {
            TotalUsers = rows.Count,
            ActiveUsers = rows.Count(r => r.IsActive),
            InactiveUsers = rows.Count(r => !r.IsActive),
            UsersByStation = rows.GroupBy(r => new { r.StationId, r.StationName }).Select(g => new MobileStationCount(g.Key.StationId ?? 0, g.Key.StationName, g.Count())).OrderBy(g => g.StationName).ToList(),
            Users = rows
        });
    }

    [HttpGet]
    public async Task<IActionResult> Create() => View("Form", await HydrateAsync(new MobileUserEditViewModel { IsActive = true, Role = Roles.Operator }));

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(MobileUserEditViewModel model)
    {
        if (string.IsNullOrWhiteSpace(model.NewPassword)) ModelState.AddModelError(nameof(model.NewPassword), "Enter an initial password for this account.");
        if (!await IsValidStationAsync(model.StationId)) ModelState.AddModelError(nameof(model.StationId), "Select an active station.");
        ValidateRoleAndPermissions(model);
        if (await _users.FindByNameAsync(model.Username) is not null) ModelState.AddModelError(nameof(model.Username), "This username is already in use.");
        if (await _users.FindByEmailAsync(model.Email) is not null) ModelState.AddModelError(nameof(model.Email), "This email is already in use.");
        if (!ModelState.IsValid) return View("Form", await HydrateAsync(model));

        await using var transaction = await _db.Database.BeginTransactionAsync();
        var user = new ApplicationUser
        {
            UserName = model.Username.Trim(),
            Email = model.Email.Trim(),
            PhoneNumber = string.IsNullOrWhiteSpace(model.PhoneNumber) ? null : model.PhoneNumber.Trim(),
            FullName = model.FullName.Trim(),
            StationId = model.StationId,
            IsActive = model.IsActive,
            IsMobileUser = true,
            EmailConfirmed = true,
            CreatedAt = DateTime.UtcNow
        };
        var create = await _users.CreateAsync(user, model.NewPassword!);
        if (!create.Succeeded)
        {
            await transaction.RollbackAsync();
            AddIdentityErrors(create);
            return View("Form", await HydrateAsync(model));
        }
        var roleResult = await _users.AddToRoleAsync(user, model.Role);
        if (!roleResult.Succeeded)
        {
            await transaction.RollbackAsync();
            AddIdentityErrors(roleResult);
            return View("Form", await HydrateAsync(model));
        }
        await SavePermissionsAsync(user.Id, model.Permissions);
        await _audit.LogAsync(ActorId(), "MobileUser.Create", $"Created mobile account {user.Id} ({user.UserName}); station #{user.StationId}; role={model.Role}; permissions={string.Join(',', model.Permissions.Distinct())}", HttpContext.Connection.RemoteIpAddress?.ToString());
        await transaction.CommitAsync();
        TempData["Success"] = $"Mobile user {user.FullName} created.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(string id)
    {
        var user = await FindMobileUserAsync(id);
        if (user is null) return NotFound();
        var roles = await _users.GetRolesAsync(user);
        var model = new MobileUserEditViewModel
        {
            UserId = user.Id,
            FullName = user.FullName,
            Username = user.UserName ?? string.Empty,
            Email = user.Email ?? string.Empty,
            PhoneNumber = user.PhoneNumber,
            StationId = user.StationId ?? 0,
            Role = roles.FirstOrDefault(role => AllowedRoles.Contains(role, StringComparer.Ordinal)) ?? Roles.Operator,
            IsActive = user.IsActive,
            Permissions = await _db.MobileUserPermissions.Where(p => p.UserId == user.Id).Select(p => p.PermissionKey).ToListAsync()
        };
        return View("Form", await HydrateAsync(model));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(MobileUserEditViewModel model)
    {
        if (string.IsNullOrWhiteSpace(model.UserId)) return BadRequest();
        var user = await FindMobileUserAsync(model.UserId);
        if (user is null) return NotFound();
        if (!await IsValidStationAsync(model.StationId)) ModelState.AddModelError(nameof(model.StationId), "Select an active station.");
        ValidateRoleAndPermissions(model);
        var sameName = await _users.FindByNameAsync(model.Username);
        if (sameName is not null && sameName.Id != user.Id) ModelState.AddModelError(nameof(model.Username), "This username is already in use.");
        var sameEmail = await _users.FindByEmailAsync(model.Email);
        if (sameEmail is not null && sameEmail.Id != user.Id) ModelState.AddModelError(nameof(model.Email), "This email is already in use.");
        if (!ModelState.IsValid) return View("Form", await HydrateAsync(model));

        var previousRole = (await _users.GetRolesAsync(user)).FirstOrDefault();
        var previousPermissions = await _db.MobileUserPermissions.Where(p => p.UserId == user.Id).Select(p => p.PermissionKey).OrderBy(x => x).ToListAsync();
        var newPermissions = model.Permissions.Distinct(StringComparer.Ordinal).OrderBy(x => x).ToList();
        var changed = previousRole != model.Role || user.StationId != model.StationId || user.IsActive != model.IsActive || !previousPermissions.SequenceEqual(newPermissions);
        await using var transaction = await _db.Database.BeginTransactionAsync();

        user.FullName = model.FullName.Trim();
        user.UserName = model.Username.Trim();
        user.Email = model.Email.Trim();
        user.PhoneNumber = string.IsNullOrWhiteSpace(model.PhoneNumber) ? null : model.PhoneNumber.Trim();
        user.StationId = model.StationId;
        user.IsActive = model.IsActive;
        var update = await _users.UpdateAsync(user);
        if (!update.Succeeded)
        {
            await transaction.RollbackAsync();
            AddIdentityErrors(update);
            return View("Form", await HydrateAsync(model));
        }

        var currentRoles = await _users.GetRolesAsync(user);
        var remove = await _users.RemoveFromRolesAsync(user, currentRoles);
        if (!remove.Succeeded)
        {
            await transaction.RollbackAsync();
            AddIdentityErrors(remove);
            return View("Form", await HydrateAsync(model));
        }
        var add = await _users.AddToRoleAsync(user, model.Role);
        if (!add.Succeeded)
        {
            await transaction.RollbackAsync();
            AddIdentityErrors(add);
            return View("Form", await HydrateAsync(model));
        }
        await SavePermissionsAsync(user.Id, newPermissions);
        if (changed || !model.IsActive) await _tokens.RevokeAllAsync(user.Id);
        await _audit.LogAsync(ActorId(), "MobileUser.Update", $"Updated mobile account {user.Id}; station #{user.StationId}; role={model.Role}; active={user.IsActive}; permissions={string.Join(',', newPermissions)}", HttpContext.Connection.RemoteIpAddress?.ToString());
        await transaction.CommitAsync();
        TempData["Success"] = $"Mobile user {user.FullName} updated.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> ResetPassword(string id)
    {
        var user = await FindMobileUserAsync(id);
        return user is null ? NotFound() : View(new MobilePasswordResetViewModel { UserId = user.Id, FullName = user.FullName });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetPassword(MobilePasswordResetViewModel model)
    {
        var user = await FindMobileUserAsync(model.UserId);
        if (user is null) return NotFound();
        if (!ModelState.IsValid) { model.FullName = user.FullName; return View(model); }
        var token = await _users.GeneratePasswordResetTokenAsync(user);
        var result = await _users.ResetPasswordAsync(user, token, model.NewPassword);
        if (!result.Succeeded)
        {
            AddIdentityErrors(result);
            model.FullName = user.FullName;
            return View(model);
        }
        await _tokens.RevokeAllAsync(user.Id);
        await _audit.LogAsync(ActorId(), "MobileUser.PasswordReset", $"Reset password and revoked mobile sessions for {user.Id} ({user.UserName})", HttpContext.Connection.RemoteIpAddress?.ToString());
        TempData["Success"] = $"Password reset for {user.FullName}; all active mobile sessions were revoked.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleActive(string id)
    {
        var user = await FindMobileUserAsync(id);
        if (user is null) return NotFound();
        user.IsActive = !user.IsActive;
        var result = await _users.UpdateAsync(user);
        if (!result.Succeeded) { AddIdentityErrors(result); return RedirectToAction(nameof(Index)); }
        if (!user.IsActive) await _tokens.RevokeAllAsync(user.Id);
        await _audit.LogAsync(ActorId(), user.IsActive ? "MobileUser.Activate" : "MobileUser.Deactivate", $"Mobile account {user.Id} ({user.UserName}) active={user.IsActive}; sessions revoked on deactivation", HttpContext.Connection.RemoteIpAddress?.ToString());
        TempData["Success"] = $"{user.FullName} {(user.IsActive ? "activated" : "deactivated")}.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RevokeSessions(string id)
    {
        var user = await FindMobileUserAsync(id);
        if (user is null) return NotFound();
        await _tokens.RevokeAllAsync(user.Id);
        await _audit.LogAsync(ActorId(), "MobileUser.RevokeSessions", $"Revoked all mobile sessions for {user.Id} ({user.UserName})", HttpContext.Connection.RemoteIpAddress?.ToString());
        TempData["Success"] = $"All mobile sessions for {user.FullName} have been revoked.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<MobileUserEditViewModel> HydrateAsync(MobileUserEditViewModel model)
    {
        model.PermissionOptions = MobilePermissionKeys.All.Select(key => new MobilePermissionOption(key, MobilePermissionKeys.Label(key))).ToList();
        model.Stations = await _db.Stations.Where(s => s.IsActive).OrderBy(s => s.Name).Select(s => new MobileStationOption(s.Id, s.Name)).ToListAsync();
        model.Roles = new List<MobileRoleOption>
        {
            new(Roles.Operator, "Station Operator"),
            new(Roles.StationManager, "Station Manager")
        };
        return model;
    }

    private void ValidateRoleAndPermissions(MobileUserEditViewModel model)
    {
        if (!AllowedRoles.Contains(model.Role, StringComparer.Ordinal)) ModelState.AddModelError(nameof(model.Role), "Choose an approved mobile operational role.");
        if (model.Permissions.Any(p => !MobilePermissionKeys.All.Contains(p, StringComparer.Ordinal))) ModelState.AddModelError(nameof(model.Permissions), "One or more selected mobile permissions are invalid.");
    }

    private Task<bool> IsValidStationAsync(int stationId) => _db.Stations.AnyAsync(s => s.Id == stationId && s.IsActive);
    private Task<ApplicationUser?> FindMobileUserAsync(string id) => _users.Users.SingleOrDefaultAsync(u => u.Id == id && u.IsMobileUser);
    private string ActorId() => _users.GetUserId(User)!;

    private async Task SavePermissionsAsync(string userId, IEnumerable<string> permissions)
    {
        var existing = await _db.MobileUserPermissions.Where(p => p.UserId == userId).ToListAsync();
        _db.MobileUserPermissions.RemoveRange(existing);
        var actor = ActorId();
        foreach (var permission in permissions.Distinct(StringComparer.Ordinal))
            _db.MobileUserPermissions.Add(new MobileUserPermission { UserId = userId, PermissionKey = permission, GrantedByUserId = actor, GrantedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
    }

    private void AddIdentityErrors(IdentityResult result)
    {
        foreach (var error in result.Errors) ModelState.AddModelError(string.Empty, error.Description);
    }
}
