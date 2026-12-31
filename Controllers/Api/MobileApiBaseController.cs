using System.Security.Claims;
using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services;
using GasStationSystem.Services.Interfaces;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Controllers.Api;

/// <summary>
/// Shared plumbing for the mobile API: identity, station scope, audit, and pagination.
/// Every derived controller authenticates exclusively through the mobile bearer scheme.
/// </summary>
[ApiController]
public abstract class MobileApiBaseController : ControllerBase
{
    protected readonly ApplicationDbContext Db;
    protected readonly IStationScopeService StationScope;
    protected readonly IAuditService Audit;
    protected readonly UserManager<ApplicationUser> Users;

    protected MobileApiBaseController(ApplicationDbContext db, IStationScopeService stationScope, IAuditService audit, UserManager<ApplicationUser> users)
    {
        Db = db;
        StationScope = stationScope;
        Audit = audit;
        Users = users;
    }

    protected string CurrentUserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
    protected bool IsSuperAdmin => User.IsInRole(Roles.SuperAdministrator);
    protected bool IsAuditor => User.IsInRole(Roles.Auditor);
    protected bool IsTradeOffice => User.IsInRole(Roles.TradeOfficeController);
    protected bool IsStationRole => User.IsInRole(Roles.Operator) || User.IsInRole(Roles.StationManager);

    protected Task<List<int>?> VisibleStationIdsAsync() => StationScope.GetVisibleStationIdsAsync(User);
    protected Task<bool> CanAccessStationAsync(int stationId) => StationScope.CanAccessStationAsync(User, stationId);
    protected Task<ApplicationUser?> LoadCurrentUserAsync() => Users.FindByIdAsync(CurrentUserId);

    /// <summary>Station the account belongs to; 0 for central accounts without one.</summary>
    protected async Task<int> PrimaryStationIdAsync()
    {
        var user = await LoadCurrentUserAsync();
        return user?.StationId ?? 0;
    }

    /// <summary>
    /// Resolves a station filter. Null stationId means "the caller's station" for station
    /// staff, and all visible stations for central roles (returned as 0 = all).
    /// Returns null when the requested station is outside the caller's scope.
    /// </summary>
    protected async Task<int?> ResolveStationFilterAsync(int? requested)
    {
        var visible = await VisibleStationIdsAsync();
        if (requested is > 0)
            return visible is null || visible.Contains(requested.Value) ? requested : null;
        var user = await LoadCurrentUserAsync();
        if (user?.StationId is > 0) return user.StationId;
        if (visible is { Count: > 0 }) return visible[0];
        return 0;
    }

    protected IActionResult Forbidden(string error = "You do not have access to this resource.") =>
        StatusCode(StatusCodes.Status403Forbidden, new { error });

    protected IActionResult BadRequestError(string error) => BadRequest(new { error });

    protected IActionResult ConflictError(string error) => Conflict(new { error });

    protected Task WriteAuditAsync(string action, string details) =>
        Audit.LogAsync(CurrentUserId, action, details, HttpContext.Connection.RemoteIpAddress?.ToString());

    protected static int PageSize(int? take, int fallback = 50, int max = 200) =>
        Math.Clamp(take ?? fallback, 1, max);

    protected async Task<List<int>> VehiclesVisibleAtStationsAsync(List<int>? stationIds)
    {
        if (stationIds is null) return await Db.Vehicles.Select(v => v.Id).ToListAsync();
        return await Db.FuelTransactions.Where(t => stationIds.Contains(t.StationId)).Select(t => t.VehicleId).Distinct().ToListAsync();
    }
}
