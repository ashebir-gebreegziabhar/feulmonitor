using System.Security.Claims;
using GasStationSystem.Models;

namespace GasStationSystem.Services.Interfaces;

public interface IVehicleManagementService
{
    void EnsureCanRegister(ClaimsPrincipal user);
    Task RegisterAsync(Vehicle vehicle, ClaimsPrincipal user);
    Task UpdateAsync(Vehicle vehicle, ClaimsPrincipal user);
    Task DisableAsync(Vehicle vehicle, ClaimsPrincipal user);
}
