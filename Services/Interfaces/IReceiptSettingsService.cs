using GasStationSystem.Models;

namespace GasStationSystem.Services.Interfaces;

public interface IReceiptSettingsService
{
    /// <summary>
    /// Returns the station's own receipt settings if configured, otherwise falls back
    /// to the system-wide default (StationId == null), otherwise a hard-coded default.
    /// </summary>
    Task<ReceiptSettings> GetEffectiveSettingsAsync(int? stationId);

    Task<ReceiptSettings> SaveAsync(ReceiptSettings settings, string updatedByUserId);
}
