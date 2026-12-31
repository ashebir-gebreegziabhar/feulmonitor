using GasStationSystem.Models;

namespace GasStationSystem.Services.Interfaces;

public interface IStationPriceService
{
    /// <summary>
    /// Current effective price for this station+fuel type: the most recent
    /// StationFuelPrice row whose EffectiveDate has arrived. Falls back to the
    /// fuel type's base PricePerUnit if the station has never set its own price.
    /// </summary>
    Task<decimal> GetCurrentPriceAsync(int stationId, int fuelTypeId);

    Task<List<StationFuelPrice>> GetPriceHistoryAsync(int stationId, int fuelTypeId);

    /// <summary>
    /// Records a new price. effectiveDate may be in the future to support scheduled
    /// price changes — GetCurrentPriceAsync simply won't pick it up until then.
    /// </summary>
    Task<StationFuelPrice> SetPriceAsync(int stationId, int fuelTypeId, decimal newPrice, DateTime effectiveDate, string changedByUserId);
}
