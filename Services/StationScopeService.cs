using System.Security.Claims;
using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Services;

public class StationScopeService : IStationScopeService
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ApplicationDbContext _db;

    public StationScopeService(UserManager<ApplicationUser> userManager, ApplicationDbContext db)
    {
        _userManager = userManager;
        _db = db;
    }

    public async Task<List<int>?> GetVisibleStationIdsAsync(ClaimsPrincipal principal)
    {
        if (Roles.UnrestrictedVisibility.Any(principal.IsInRole))
        {
            return null; // sees all stations
        }

        var user = await _userManager.GetUserAsync(principal);
        if (user is null) return new List<int>(); // fails closed

        var stationIds = new List<int>();
        if (user.StationId.HasValue) stationIds.Add(user.StationId.Value);

        var additional = await _db.AdminStationAssignments
            .Where(a => a.UserId == user.Id)
            .Select(a => a.StationId)
            .ToListAsync();

        stationIds.AddRange(additional);
        return stationIds.Distinct().ToList();
    }

    public async Task<bool> CanAccessStationAsync(ClaimsPrincipal principal, int stationId)
    {
        var visible = await GetVisibleStationIdsAsync(principal);
        return visible is null || visible.Contains(stationId);
    }
}
