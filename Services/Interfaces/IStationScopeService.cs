using System.Security.Claims;

namespace GasStationSystem.Services.Interfaces;

public interface IStationScopeService
{
    /// <summary>
    /// Returns every station ID this user may see, or null if the user has unrestricted
    /// (all-station) visibility (Super Administrator, Administrator, Regional Manager,
    /// Auditor — see Roles.UnrestrictedVisibility). A restricted user's visible set is
    /// their primary assigned station (ApplicationUser.StationId) plus any additional
    /// stations granted via AdminStationAssignment. An empty (non-null) list means the
    /// account is restricted but has no station assigned at all — fails closed.
    /// </summary>
    Task<List<int>?> GetVisibleStationIdsAsync(ClaimsPrincipal user);

    /// <summary>True if this user may view data for the given station.</summary>
    Task<bool> CanAccessStationAsync(ClaimsPrincipal user, int stationId);
}
