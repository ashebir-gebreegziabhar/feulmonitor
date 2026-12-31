using GasStationSystem.Models;

namespace GasStationSystem.Services.Interfaces;

public class ThresholdEvaluationResult
{
    public bool IsAllowed { get; set; } = true;
    public string? WarningMessage { get; set; }
    public RefillThreshold? MatchedRule { get; set; }
}

public interface IRefillThresholdService
{
    /// <summary>
    /// Checks a proposed refill (vehicle + station tank + requested quantity) against
    /// configured thresholds. Precedence, most specific wins: Vehicle > VehicleCategory
    /// > FuelType > Station > (no rule configured = no restriction beyond raw tank stock).
    /// Also always enforces: requested quantity cannot exceed what's physically in the tank.
    /// </summary>
    Task<ThresholdEvaluationResult> EvaluateAsync(Vehicle vehicle, Tank tank, decimal requestedQuantity);
}
