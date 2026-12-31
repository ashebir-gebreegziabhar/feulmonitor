using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Services;

public class ReceiptSettingsService : IReceiptSettingsService
{
    private readonly ApplicationDbContext _db;

    public ReceiptSettingsService(ApplicationDbContext db)
    {
        _db = db;
    }

    public async Task<ReceiptSettings> GetEffectiveSettingsAsync(int? stationId)
    {
        if (stationId.HasValue)
        {
            var stationSettings = await _db.ReceiptSettings.FirstOrDefaultAsync(r => r.StationId == stationId.Value);
            if (stationSettings is not null) return stationSettings;
        }

        var globalDefault = await _db.ReceiptSettings.FirstOrDefaultAsync(r => r.StationId == null);
        return globalDefault ?? new ReceiptSettings(); // hard-coded model defaults if nothing configured yet
    }

    public async Task<ReceiptSettings> SaveAsync(ReceiptSettings settings, string updatedByUserId)
    {
        settings.UpdatedByUserId = updatedByUserId;
        settings.UpdatedAt = DateTime.UtcNow;

        var existing = await _db.ReceiptSettings.FirstOrDefaultAsync(r => r.StationId == settings.StationId);
        if (existing is null)
        {
            _db.ReceiptSettings.Add(settings);
        }
        else
        {
            existing.CompanyName = settings.CompanyName;
            existing.CompanyLogoUrl = settings.CompanyLogoUrl;
            existing.DisplayAddress = settings.DisplayAddress;
            existing.DisplayPhone = settings.DisplayPhone;
            existing.DisplayEmail = settings.DisplayEmail;
            existing.Website = settings.Website;
            existing.TaxNumber = settings.TaxNumber;
            existing.FooterMessage = settings.FooterMessage;
            existing.ThankYouMessage = settings.ThankYouMessage;
            existing.ReturnPolicy = settings.ReturnPolicy;
            existing.ShowQrCode = settings.ShowQrCode;
            existing.PaperWidth = settings.PaperWidth;
            existing.FontSizePt = settings.FontSizePt;
            existing.UpdatedAt = settings.UpdatedAt;
            existing.UpdatedByUserId = settings.UpdatedByUserId;
            settings = existing;
        }

        await _db.SaveChangesAsync();
        return settings;
    }
}
