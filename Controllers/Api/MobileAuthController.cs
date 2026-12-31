using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services;
using GasStationSystem.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Controllers.Api;

public sealed class MobileLoginRequest
{
    [Required, StringLength(256)] public string Identifier { get; set; } = string.Empty;
    [Required, StringLength(256)] public string Password { get; set; } = string.Empty;
}

public sealed class MobileChangePasswordRequest
{
    [Required] public string CurrentPassword { get; set; } = string.Empty;
    [Required, MinLength(8)] public string NewPassword { get; set; } = string.Empty;
}

[ApiController]
[Route("api/mobile/auth")]
public sealed class MobileAuthController : ControllerBase
{
    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly SignInManager<ApplicationUser> _signIn;
    private readonly IMobileAccessTokenService _tokens;
    private readonly IAuditService _audit;

    public MobileAuthController(ApplicationDbContext db, UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn, IMobileAccessTokenService tokens, IAuditService audit)
    {
        _db = db;
        _users = users;
        _signIn = signIn;
        _tokens = tokens;
        _audit = audit;
    }

    [AllowAnonymous, HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] MobileLoginRequest model)
    {
        var identifier = model.Identifier.Trim();
        var user = identifier.Contains('@')
            ? await _users.FindByEmailAsync(identifier)
            : await _users.FindByNameAsync(identifier);
        if (user is null || !user.IsActive || (user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow))
            return Unauthorized(new { error = "Invalid mobile credentials or inactive account." });

        var roles = await _users.GetRolesAsync(user);
        if (!roles.Any(role => MobileRoles.Supported.Contains(role, StringComparer.Ordinal)))
            return Unauthorized(new { error = "This account has no role supported by the mobile application." });

        var password = await _signIn.CheckPasswordSignInAsync(user, model.Password, lockoutOnFailure: true);
        if (!password.Succeeded)
            return Unauthorized(new { error = password.IsLockedOut ? "Account is temporarily locked." : "Invalid mobile credentials or inactive account." });

        // Station staff need an explicit mobile grant and a live station assignment. Central
        // roles (Super Admin, Trade Office, Auditor) use their existing web accounts directly.
        var stationBound = roles.Any(role => MobileRoles.StationBound.Contains(role, StringComparer.Ordinal));
        if (stationBound && !user.IsMobileUser)
            return Unauthorized(new { error = "Mobile access has not been granted for this station account. Contact the Super Administrator." });
        if (stationBound && (!user.StationId.HasValue || !await _db.Stations.AnyAsync(s => s.Id == user.StationId.Value && s.IsActive)))
            return Unauthorized(new { error = "The account has no active assigned station. Contact the administrator." });

        var issued = await _tokens.IssueAsync(user, HttpContext.Connection.RemoteIpAddress?.ToString());
        user.LastMobileLoginAtUtc = DateTime.UtcNow;
        var updated = await _users.UpdateAsync(user);
        if (!updated.Succeeded)
        {
            await _tokens.RevokeAsync(issued.SessionId, user.Id);
            return StatusCode(StatusCodes.Status500InternalServerError, new { error = "Could not complete sign-in." });
        }

        await _audit.LogAsync(user.Id, "Mobile.Login", $"Mobile login for {user.UserName}", HttpContext.Connection.RemoteIpAddress?.ToString());
        return Ok(await BuildIdentityResponseAsync(user, issued.AccessToken, issued.ExpiresAtUtc));
    }

    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme), HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        if (!Guid.TryParse(User.FindFirstValue(MobileBearerDefaults.SessionClaim), out var sessionId)) return Unauthorized();
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        await _tokens.RevokeAsync(sessionId, userId);
        await _audit.LogAsync(userId, "Mobile.Logout", "Mobile access session revoked", HttpContext.Connection.RemoteIpAddress?.ToString());
        return NoContent();
    }

    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme), HttpGet("me")]
    public async Task<IActionResult> Me()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var user = await _users.FindByIdAsync(userId);
        if (user is null || !user.IsActive) return Unauthorized();
        var roles = await _users.GetRolesAsync(user);
        if (!roles.Any(role => MobileRoles.Supported.Contains(role, StringComparer.Ordinal))) return Unauthorized();
        return Ok(await BuildIdentityResponseAsync(user, null, null));
    }

    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme), HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword([FromBody] MobileChangePasswordRequest model)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var user = await _users.FindByIdAsync(userId);
        if (user is null || !user.IsActive) return Unauthorized();
        var result = await _users.ChangePasswordAsync(user, model.CurrentPassword, model.NewPassword);
        if (!result.Succeeded) return BadRequest(new { errors = result.Errors.Select(e => e.Description) });
        await _tokens.RevokeAllAsync(user.Id);
        await _audit.LogAsync(user.Id, "Mobile.PasswordChange", "Mobile user changed password; all mobile sessions revoked", HttpContext.Connection.RemoteIpAddress?.ToString());
        return NoContent();
    }

    private async Task<object> BuildIdentityResponseAsync(ApplicationUser user, string? accessToken, DateTime? expiresAt)
    {
        var roles = await _users.GetRolesAsync(user);
        var unrestricted = roles.Any(role => Roles.UnrestrictedVisibility.Contains(role, StringComparer.Ordinal));
        var isAuditor = roles.Contains(Roles.Auditor, StringComparer.Ordinal);
        var isSuperAdmin = roles.Contains(Roles.SuperAdministrator, StringComparer.Ordinal);
        var isTradeOffice = roles.Contains(Roles.TradeOfficeController, StringComparer.Ordinal);

        var permissions = await _db.MobileUserPermissions.Where(p => p.UserId == user.Id).Select(p => p.PermissionKey).ToListAsync();
        if (isSuperAdmin || isAuditor) permissions.AddRange(MobilePermissionKeys.All);
        else if (isTradeOffice) permissions.AddRange(new[]
        {
            MobilePermissionKeys.VehiclesView, MobilePermissionKeys.TransactionsView,
            MobilePermissionKeys.InvoicesManage, MobilePermissionKeys.DashboardView, MobilePermissionKeys.ReportsView
        });
        permissions = permissions.Distinct(StringComparer.Ordinal).Where(p => MobilePermissionKeys.All.Contains(p, StringComparer.Ordinal)).OrderBy(x => x).ToList();

        var station = user.StationId.HasValue ? await _db.Stations.Where(s => s.Id == user.StationId.Value).Select(s => new { s.Id, s.Name }).SingleOrDefaultAsync() : null;
        var stationQuery = _db.Stations.Where(s => s.IsActive).AsQueryable();
        if (!unrestricted)
        {
            var assigned = new List<int>();
            if (user.StationId.HasValue) assigned.Add(user.StationId.Value);
            assigned.AddRange(await _db.AdminStationAssignments.Where(a => a.UserId == user.Id).Select(a => a.StationId).ToListAsync());
            var ids = assigned.Distinct().ToList();
            stationQuery = stationQuery.Where(s => ids.Contains(s.Id));
        }
        var stations = await stationQuery.OrderBy(s => s.Name)
            .Select(s => new { s.Id, s.Name, s.StationCode, s.City, s.Region, s.Latitude, s.Longitude })
            .ToListAsync();

        return new
        {
            accessToken,
            tokenType = accessToken is null ? null : "Bearer",
            expiresAtUtc = expiresAt,
            user = new
            {
                user.Id,
                user.FullName,
                user.UserName,
                user.Email,
                user.PhoneNumber,
                user.IsMobileUser,
                station,
                roles,
                permissions,
                isUnrestricted = unrestricted,
                isReadOnly = isAuditor && !isSuperAdmin
            },
            stations,
            capabilities = new
            {
                canApproveOverrides = isSuperAdmin,
                canRequestOverrides = isTradeOffice,
                canManageInventory = isTradeOffice,
                canManageStations = isSuperAdmin || isTradeOffice,
                canManageUsers = isSuperAdmin,
                canManageConfiguration = isSuperAdmin,
                canReadAudit = isAuditor || isSuperAdmin,
                canDispense = permissions.Contains(MobilePermissionKeys.FuelDispense, StringComparer.Ordinal),
                canRegisterVehicles = permissions.Contains(MobilePermissionKeys.VehiclesRegister, StringComparer.Ordinal)
            }
        };
    }
}
