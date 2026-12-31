using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services;
using GasStationSystem.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Controllers.Api;

/// <summary>
/// Super-Admin-only mobile account management. Station Manager and Operator accounts must be
/// flagged as mobile users, belong to an active station, and receive explicit permission grants.
/// </summary>
[Route("api/mobile/users")]
[Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator)]
public class MobileUsersApiController : MobileApiBaseController
{
    private static readonly string[] AllowedRoles = { Roles.Operator, Roles.StationManager };
    private readonly IMobileAccessTokenService _tokens;

    public MobileUsersApiController(ApplicationDbContext db, IStationScopeService stationScope, IAuditService audit,
        UserManager<ApplicationUser> users, IMobileAccessTokenService tokens) : base(db, stationScope, audit, users)
    {
        _tokens = tokens;
    }

    public sealed record CreateUserRequest(string FullName, string Username, string Email, string? PhoneNumber,
        int StationId, string Role, List<string>? Permissions, bool IsActive, string Password);
    public sealed record UpdateUserRequest(string FullName, string Username, string Email, string? PhoneNumber,
        int StationId, string Role, List<string>? Permissions, bool IsActive);
    public sealed record PasswordResetRequest(string NewPassword);

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] int? stationId, [FromQuery] string? q, [FromQuery] string? role, [FromQuery] bool? active)
    {
        var query = Users.Users.AsNoTracking().Where(u => u.IsMobileUser);
        if (stationId is > 0) query = query.Where(u => u.StationId == stationId.Value);
        if (active.HasValue) query = query.Where(u => u.IsActive == active.Value);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToUpperInvariant();
            query = query.Where(u => u.FullName.ToUpper().Contains(term) || (u.UserName != null && u.UserName.ToUpper().Contains(term)) || (u.Email != null && u.Email.ToUpper().Contains(term)));
        }
        var rows = await query.OrderBy(u => u.FullName).Take(500).ToListAsync();
        var grants = await Db.MobileUserPermissions.AsNoTracking().ToListAsync();
        var stations = await Db.Stations.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Name);
        var userRoles = new Dictionary<string, List<string>>();
        foreach (var user in rows) userRoles[user.Id] = (await Users.GetRolesAsync(user)).ToList();

        if (!string.IsNullOrWhiteSpace(role))
            rows = rows.Where(u => userRoles[u.Id].Contains(role.Trim(), StringComparer.Ordinal)).ToList();

        return Ok(rows.Select(u => new
        {
            u.Id,
            u.FullName,
            username = u.UserName,
            u.Email,
            u.PhoneNumber,
            u.StationId,
            stationName = u.StationId.HasValue && stations.TryGetValue(u.StationId.Value, out var sn) ? sn : "Unassigned",
            role = userRoles[u.Id].FirstOrDefault(r => AllowedRoles.Contains(r, StringComparer.Ordinal)) ?? userRoles[u.Id].FirstOrDefault(),
            permissions = grants.Where(g => g.UserId == u.Id && MobilePermissionKeys.All.Contains(g.PermissionKey, StringComparer.Ordinal))
                .Select(g => g.PermissionKey).OrderBy(p => p).ToList(),
            u.IsActive,
            u.LastMobileLoginAtUtc
        }));
    }

    [HttpGet("options")]
    public async Task<IActionResult> Options()
    {
        var stations = await Db.Stations.Where(s => s.IsActive).OrderBy(s => s.Name).Select(s => new { s.Id, s.Name }).ToListAsync();
        return Ok(new
        {
            roles = new[]
            {
                new { value = Roles.Operator, label = "Station Operator" },
                new { value = Roles.StationManager, label = "Station Manager" }
            },
            permissions = MobilePermissionKeys.All.Select(k => new { key = k, label = MobilePermissionKeys.Label(k) }),
            stations
        });
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> Detail(string id)
    {
        var user = await Users.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id && u.IsMobileUser);
        if (user is null) return NotFound();
        var roles = await Users.GetRolesAsync(user);
        var stationName = user.StationId.HasValue
            ? await Db.Stations.Where(s => s.Id == user.StationId.Value).Select(s => s.Name).FirstOrDefaultAsync()
            : null;
        var permissions = await Db.MobileUserPermissions.AsNoTracking().Where(p => p.UserId == id).Select(p => p.PermissionKey).ToListAsync();
        return Ok(new
        {
            user.Id,
            user.FullName,
            username = user.UserName,
            user.Email,
            user.PhoneNumber,
            user.StationId,
            stationName,
            role = roles.FirstOrDefault(r => AllowedRoles.Contains(r, StringComparer.Ordinal)) ?? roles.FirstOrDefault(),
            roles,
            permissions = permissions.Where(p => MobilePermissionKeys.All.Contains(p, StringComparer.Ordinal)).OrderBy(p => p).ToList(),
            user.IsActive,
            user.LastMobileLoginAtUtc,
            user.CreatedAt
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateUserRequest body)
    {
        if (string.IsNullOrWhiteSpace(body.Password)) return BadRequestError("Enter an initial password for this account.");
        var validation = await ValidateAsync(body.Username, body.Email, body.StationId, body.Role, body.Permissions, excludeUserId: null);
        if (validation is not null) return BadRequestError(validation);

        await using var transaction = await Db.Database.BeginTransactionAsync();
        var user = new ApplicationUser
        {
            UserName = body.Username.Trim(),
            Email = body.Email.Trim(),
            PhoneNumber = string.IsNullOrWhiteSpace(body.PhoneNumber) ? null : body.PhoneNumber.Trim(),
            FullName = body.FullName.Trim(),
            StationId = body.StationId,
            IsActive = body.IsActive,
            IsMobileUser = true,
            EmailConfirmed = true,
            CreatedAt = DateTime.UtcNow
        };
        var created = await Users.CreateAsync(user, body.Password);
        if (!created.Succeeded)
        {
            await transaction.RollbackAsync();
            return IdentityError(created);
        }
        var roleResult = await Users.AddToRoleAsync(user, body.Role);
        if (!roleResult.Succeeded)
        {
            await transaction.RollbackAsync();
            return IdentityError(roleResult);
        }
        await SavePermissionsAsync(user.Id, body.Permissions ?? new List<string>());
        await WriteAuditAsync("MobileUser.Create",
            $"Created mobile account {user.Id} ({user.UserName}); station #{user.StationId}; role={body.Role}; permissions={string.Join(',', body.Permissions?.Distinct() ?? Enumerable.Empty<string>())}");
        await transaction.CommitAsync();
        return Ok(new { id = user.Id });
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(string id, [FromBody] UpdateUserRequest body)
    {
        var user = await Users.Users.FirstOrDefaultAsync(u => u.Id == id && u.IsMobileUser);
        if (user is null) return NotFound();
        var validation = await ValidateAsync(body.Username, body.Email, body.StationId, body.Role, body.Permissions, excludeUserId: id);
        if (validation is not null) return BadRequestError(validation);

        var previousRole = (await Users.GetRolesAsync(user)).FirstOrDefault();
        var previousPermissions = await Db.MobileUserPermissions.Where(p => p.UserId == id).Select(p => p.PermissionKey).OrderBy(x => x).ToListAsync();
        var newPermissions = (body.Permissions ?? new List<string>()).Distinct(StringComparer.Ordinal).OrderBy(x => x).ToList();
        var changed = previousRole != body.Role || user.StationId != body.StationId || user.IsActive != body.IsActive || !previousPermissions.SequenceEqual(newPermissions);

        await using var transaction = await Db.Database.BeginTransactionAsync();
        user.FullName = body.FullName.Trim();
        user.UserName = body.Username.Trim();
        user.Email = body.Email.Trim();
        user.PhoneNumber = string.IsNullOrWhiteSpace(body.PhoneNumber) ? null : body.PhoneNumber.Trim();
        user.StationId = body.StationId;
        user.IsActive = body.IsActive;
        var updated = await Users.UpdateAsync(user);
        if (!updated.Succeeded)
        {
            await transaction.RollbackAsync();
            return IdentityError(updated);
        }
        var currentRoles = await Users.GetRolesAsync(user);
        var removed = await Users.RemoveFromRolesAsync(user, currentRoles);
        if (!removed.Succeeded)
        {
            await transaction.RollbackAsync();
            return IdentityError(removed);
        }
        var added = await Users.AddToRoleAsync(user, body.Role);
        if (!added.Succeeded)
        {
            await transaction.RollbackAsync();
            return IdentityError(added);
        }
        await SavePermissionsAsync(user.Id, newPermissions);
        if (changed || !user.IsActive) await _tokens.RevokeAllAsync(user.Id);
        await WriteAuditAsync("MobileUser.Update",
            $"Updated mobile account {user.Id}; station #{user.StationId}; role={body.Role}; active={user.IsActive}; permissions={string.Join(',', newPermissions)}");
        await transaction.CommitAsync();
        return Ok(new { id = user.Id });
    }

    [HttpPost("{id}/reset-password")]
    public async Task<IActionResult> ResetPassword(string id, [FromBody] PasswordResetRequest body)
    {
        var user = await Users.Users.FirstOrDefaultAsync(u => u.Id == id && u.IsMobileUser);
        if (user is null) return NotFound();
        if (string.IsNullOrWhiteSpace(body.NewPassword)) return BadRequestError("Enter a new password.");
        var token = await Users.GeneratePasswordResetTokenAsync(user);
        var result = await Users.ResetPasswordAsync(user, token, body.NewPassword);
        if (!result.Succeeded) return IdentityError(result);
        await _tokens.RevokeAllAsync(user.Id);
        await WriteAuditAsync("MobileUser.PasswordReset", $"Reset password and revoked mobile sessions for {user.Id} ({user.UserName}).");
        return Ok(new { id = user.Id, revokedSessions = true });
    }

    [HttpPost("{id}/toggle-active")]
    public async Task<IActionResult> ToggleActive(string id)
    {
        var user = await Users.Users.FirstOrDefaultAsync(u => u.Id == id && u.IsMobileUser);
        if (user is null) return NotFound();
        user.IsActive = !user.IsActive;
        var result = await Users.UpdateAsync(user);
        if (!result.Succeeded) return IdentityError(result);
        if (!user.IsActive) await _tokens.RevokeAllAsync(user.Id);
        await WriteAuditAsync(user.IsActive ? "MobileUser.Activate" : "MobileUser.Deactivate",
            $"Mobile account {user.Id} ({user.UserName}) active={user.IsActive}; sessions revoked on deactivation.");
        return Ok(new { id = user.Id, isActive = user.IsActive });
    }

    [HttpPost("{id}/revoke-sessions")]
    public async Task<IActionResult> RevokeSessions(string id)
    {
        var user = await Users.Users.FirstOrDefaultAsync(u => u.Id == id && u.IsMobileUser);
        if (user is null) return NotFound();
        await _tokens.RevokeAllAsync(user.Id);
        await WriteAuditAsync("MobileUser.RevokeSessions", $"Revoked all mobile sessions for {user.Id} ({user.UserName}).");
        return Ok(new { id = user.Id, revokedSessions = true });
    }

    private async Task<string?> ValidateAsync(string? username, string? email, int stationId, string role, List<string>? permissions, string? excludeUserId)
    {
        if (string.IsNullOrWhiteSpace(username) || username.Trim().Length < 3) return "Enter a username of at least 3 characters.";
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@')) return "Enter a valid email address.";
        if (!AllowedRoles.Contains(role, StringComparer.Ordinal)) return "Choose an approved mobile operational role.";
        if (!await Db.Stations.AnyAsync(s => s.Id == stationId && s.IsActive)) return "Select an active station.";
        if (permissions is not null && permissions.Any(p => !MobilePermissionKeys.All.Contains(p, StringComparer.Ordinal)))
            return "One or more selected mobile permissions are invalid.";
        var nameOwner = await Users.FindByNameAsync(username.Trim());
        if (nameOwner is not null && nameOwner.Id != excludeUserId) return "This username is already in use.";
        var emailOwner = await Users.FindByEmailAsync(email.Trim());
        if (emailOwner is not null && emailOwner.Id != excludeUserId) return "This email is already in use.";
        return null;
    }

    private async Task SavePermissionsAsync(string userId, IEnumerable<string> permissions)
    {
        var existing = await Db.MobileUserPermissions.Where(p => p.UserId == userId).ToListAsync();
        Db.MobileUserPermissions.RemoveRange(existing);
        foreach (var permission in permissions.Distinct(StringComparer.Ordinal))
            Db.MobileUserPermissions.Add(new MobileUserPermission
            {
                UserId = userId, PermissionKey = permission, GrantedByUserId = CurrentUserId, GrantedAtUtc = DateTime.UtcNow
            });
        await Db.SaveChangesAsync();
    }

    private IActionResult IdentityError(IdentityResult result) =>
        BadRequest(new { error = string.Join(" ", result.Errors.Select(e => e.Description)), errors = result.Errors.Select(e => e.Description) });
}
