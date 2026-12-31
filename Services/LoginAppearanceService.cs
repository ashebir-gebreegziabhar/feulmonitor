using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Services;

public class LoginAppearanceService : ILoginAppearanceService
{
    private readonly ApplicationDbContext _db;

    public LoginAppearanceService(ApplicationDbContext db)
    {
        _db = db;
    }

    public async Task<LoginAppearanceSettings> GetAsync()
    {
        return await _db.LoginAppearanceSettings.FirstOrDefaultAsync() ?? new LoginAppearanceSettings();
    }

    public async Task<LoginAppearanceSettings> SaveAsync(string backgroundImageUrl, string brandTitle, string brandSubtitle, string updatedByUserId)
    {
        var existing = await _db.LoginAppearanceSettings.FirstOrDefaultAsync();

        if (existing is null)
        {
            existing = new LoginAppearanceSettings();
            _db.LoginAppearanceSettings.Add(existing);
        }

        existing.BackgroundImageUrl = backgroundImageUrl;
        existing.BrandTitle = brandTitle;
        existing.BrandSubtitle = brandSubtitle;
        existing.UpdatedAt = DateTime.UtcNow;
        existing.UpdatedByUserId = updatedByUserId;

        await _db.SaveChangesAsync();
        return existing;
    }
}
