using GasStationSystem.Models;

namespace GasStationSystem.Services.Interfaces;

public interface ILoginAppearanceService
{
    /// <summary>Returns the current settings, or the model's hard-coded defaults if none exist yet.</summary>
    Task<LoginAppearanceSettings> GetAsync();

    Task<LoginAppearanceSettings> SaveAsync(string backgroundImageUrl, string brandTitle, string brandSubtitle, string updatedByUserId);
}
