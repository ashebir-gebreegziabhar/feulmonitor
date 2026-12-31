using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Services;

public class RefillThresholdService : IRefillThresholdService
{
    private readonly ApplicationDbContext _db;

    public RefillThresholdService(ApplicationDbContext db)
    {
        _db = db;
    }

    public async Task<ThresholdEvaluationResult> EvaluateAsync(Vehicle vehicle, Tank tank, decimal requestedQuantity)
    {
        // Hard physical limit: never dispense more than the tank currently holds.
        if (requestedQuantity > tank.CurrentLevel)
        {
            return new ThresholdEvaluationResult
            {
                IsAllowed = false,
                WarningMessage = $"Requested {requestedQuantity} exceeds the tank's current stock of {tank.CurrentLevel}."
            };
        }

        // Vehicle's own maximum fuel limit (Module 4).
        if (vehicle.MaximumFuelLimit > 0 && requestedQuantity > vehicle.MaximumFuelLimit)
        {
            return new ThresholdEvaluationResult
            {
                IsAllowed = false,
                WarningMessage = $"Requested {requestedQuantity} exceeds this vehicle's configured maximum of {vehicle.MaximumFuelLimit}."
            };
        }

        var rules = await _db.RefillThresholds
            .Where(t => t.StationId == tank.StationId || t.StationId == null)
            .ToListAsync();

        // Precedence: Vehicle-specific > VehicleCategory > FuelType > Station-wide.
        var matched =
            rules.FirstOrDefault(r => r.VehicleId == vehicle.Id) ??
            rules.FirstOrDefault(r => r.VehicleCategory != null && r.VehicleCategory == vehicle.VehicleType) ??
            rules.FirstOrDefault(r => r.FuelTypeId == tank.FuelTypeId && r.VehicleId == null && r.VehicleCategory == null) ??
            rules.FirstOrDefault(r => r.StationId == tank.StationId && r.VehicleId == null && r.VehicleCategory == null && r.FuelTypeId == null);

        if (matched is null)
        {
            return new ThresholdEvaluationResult { IsAllowed = true };
        }

        if (matched.MaxQuantityPerRefill.HasValue && requestedQuantity > matched.MaxQuantityPerRefill.Value)
        {
            return new ThresholdEvaluationResult
            {
                IsAllowed = false,
                MatchedRule = matched,
                WarningMessage = $"Requested {requestedQuantity} exceeds the configured limit of {matched.MaxQuantityPerRefill.Value} for this scope."
            };
        }

        var remainingAfterRefill = tank.CurrentLevel - requestedQuantity;
        if (remainingAfterRefill < matched.MinimumTankLevelAfterRefill)
        {
            return new ThresholdEvaluationResult
            {
                IsAllowed = false,
                MatchedRule = matched,
                WarningMessage = $"This refill would drop the tank to {remainingAfterRefill}, below the configured minimum of {matched.MinimumTankLevelAfterRefill}."
            };
        }

        return new ThresholdEvaluationResult { IsAllowed = true, MatchedRule = matched };
    }
}
