using System.Security.Claims;
using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;

namespace GasStationSystem.Services;

/// <summary>
/// Business-layer gate for vehicle registry writes. Operators may add vehicles, while only
/// Super Administrators may change or disable an already registered vehicle.
/// </summary>
public sealed class VehicleManagementService : IVehicleManagementService
{
    private readonly ApplicationDbContext _db;

    public VehicleManagementService(ApplicationDbContext db)
    {
        _db = db;
    }

    public void EnsureCanRegister(ClaimsPrincipal user)
    {
        var mobileStationManagerGrant = user.IsInRole(Roles.StationManager)
            && user.HasClaim("mobile_user", "true")
            && user.HasClaim("mobile_permission", MobilePermissionKeys.VehiclesRegister);
        if (!user.IsInRole(Roles.SuperAdministrator) && !user.IsInRole(Roles.StationOperator) && !mobileStationManagerGrant)
            throw new UnauthorizedAccessException("You are not authorized to register vehicles.");
    }

    public async Task RegisterAsync(Vehicle vehicle, ClaimsPrincipal user)
    {
        EnsureCanRegister(user);
        EnsurePositiveMaximumFuelLimit(vehicle.MaximumFuelLimit);

        // The database stores this quantity as numeric(18,2); keep the stored minimum
        // representable and positive rather than allowing a value to round to 0.00.
        vehicle.Status = VehicleStatus.Active;
        _db.Vehicles.Add(vehicle);
        await _db.SaveChangesAsync();
    }

    public async Task UpdateAsync(Vehicle vehicle, ClaimsPrincipal user)
    {
        EnsureCanManageExisting(user);
        EnsurePositiveMaximumFuelLimit(vehicle.MaximumFuelLimit);
        await _db.SaveChangesAsync();
    }

    public async Task DisableAsync(Vehicle vehicle, ClaimsPrincipal user)
    {
        EnsureCanManageExisting(user);
        vehicle.Status = VehicleStatus.Disabled;
        await _db.SaveChangesAsync();
    }

    private static void EnsureCanManageExisting(ClaimsPrincipal user)
    {
        if (!user.IsInRole(Roles.SuperAdministrator))
            throw new UnauthorizedAccessException("Only a Super Administrator may update or disable a registered vehicle.");
    }

    private static void EnsurePositiveMaximumFuelLimit(decimal maximumFuelLimit)
    {
        if (maximumFuelLimit < 0.01m || maximumFuelLimit > 9999999999999999.99m)
            throw new ArgumentOutOfRangeException(nameof(maximumFuelLimit), Vehicle.MaximumFuelLimitValidationMessage);
    }
}
