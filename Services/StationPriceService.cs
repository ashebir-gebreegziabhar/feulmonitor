using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;

namespace GasStationSystem.Services;

public class StationPriceService : IStationPriceService
{
    private readonly ApplicationDbContext _db;
    private readonly IAuditService _audit;
    private readonly UserManager<ApplicationUser> _users;

    public StationPriceService(ApplicationDbContext db, IAuditService audit, UserManager<ApplicationUser> users)
    { _db = db; _audit = audit; _users = users; }

    public async Task<decimal> GetCurrentPriceAsync(int stationId, int fuelTypeId)
    {
        var now = DateTime.UtcNow;

        var current = await _db.StationFuelPrices
            .Where(p => p.StationId == stationId && p.FuelTypeId == fuelTypeId && p.EffectiveDate <= now)
            .OrderByDescending(p => p.EffectiveDate)
            .FirstOrDefaultAsync();

        if (current is not null) return current.NewPrice;

        // No station-specific price configured yet — fall back to the fuel type's base price.
        var fuelType = await _db.FuelTypes.FindAsync(fuelTypeId);
        return fuelType?.PricePerUnit ?? 0;
    }

    public async Task<List<StationFuelPrice>> GetPriceHistoryAsync(int stationId, int fuelTypeId)
    {
        return await _db.StationFuelPrices
            .Where(p => p.StationId == stationId && p.FuelTypeId == fuelTypeId)
            .OrderByDescending(p => p.EffectiveDate)
            .ToListAsync();
    }

    public async Task<StationFuelPrice> SetPriceAsync(int stationId, int fuelTypeId, decimal newPrice, DateTime effectiveDate, string changedByUserId)
    {
        var actor = await _users.FindByIdAsync(changedByUserId);
        if (actor is null || !await _users.IsInRoleAsync(actor, Roles.SuperAdministrator)) throw new UnauthorizedAccessException("Only a Super Admin may change station prices.");
        if (newPrice <= 0 || !await _db.Stations.AnyAsync(s => s.Id == stationId) || !await _db.FuelTypes.AnyAsync(f => f.Id == fuelTypeId)) throw new InvalidOperationException("Station, fuel type and positive price are required.");
        var previousPrice = await GetCurrentPriceAsync(stationId, fuelTypeId);

        var record = new StationFuelPrice
        {
            StationId = stationId,
            FuelTypeId = fuelTypeId,
            PreviousPrice = previousPrice,
            NewPrice = newPrice,
            EffectiveDate = effectiveDate,
            ChangedByUserId = changedByUserId,
            CreatedAt = DateTime.UtcNow
        };

        _db.StationFuelPrices.Add(record);
        await _db.SaveChangesAsync();

        await _audit.LogAsync(changedByUserId, "StationFuelPrice.Set",
            $"Station {stationId}, FuelType {fuelTypeId}: {previousPrice:C} -> {newPrice:C}, effective {effectiveDate:yyyy-MM-dd HH:mm}");

        return record;
    }
}
