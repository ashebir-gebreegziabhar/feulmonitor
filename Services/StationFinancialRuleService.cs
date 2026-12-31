using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using GasStationSystem.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Services;

public class StationFinancialRuleService : IStationFinancialRuleService
{
    private readonly ApplicationDbContext _db;
    private readonly IAuditService _audit;

    public StationFinancialRuleService(ApplicationDbContext db, IAuditService audit)
    { _db = db; _audit = audit; }

    public async Task<ApplicableFinancialRule> GetApplicableAsync(int stationId, int fuelTypeId, DateTime? atUtc = null)
    {
        var at = DateTime.SpecifyKind(atUtc ?? DateTime.UtcNow, DateTimeKind.Utc);
        var row = await _db.StationFinancialRules.AsNoTracking()
            .Where(r => r.StationId == stationId && r.FuelTypeId == fuelTypeId
                && r.EffectiveFromUtc <= at && (!r.EffectiveToUtc.HasValue || r.EffectiveToUtc > at))
            .OrderByDescending(r => r.EffectiveFromUtc).ThenByDescending(r => r.Id)
            .FirstOrDefaultAsync();
        if (row is not null)
            return new ApplicableFinancialRule(row.Id, row.ServiceChargeEnabled, row.ServiceChargePerLiter,
                row.TaxEnabled, row.TaxCalculationMode, row.TaxPerLiter, row.TaxRatePercent);

        // A missing station/fuel pair has no fees enabled. Never fall back to a
        // global rule: new stations must be configured explicitly by a Super Admin.
        return new ApplicableFinancialRule(null, false, 0m, false, TaxCalculationModes.FixedPerLiter, 0m, 0m);
    }

    // Single source of truth for sale pricing. Both the MVC POS and the mobile API use
    // this so the two entry points can never drift apart.
    public FuelChargeBreakdown CalculateCharges(decimal quantity, decimal unitPrice, decimal discountAmount, ApplicableFinancialRule rule)
    {
        var fuelSubtotal = quantity * unitPrice;
        var discount = Math.Min(Math.Max(0m, discountAmount), fuelSubtotal);
        var taxableBase = fuelSubtotal - discount;
        var servicePerLiter = rule.ServiceChargeEnabled ? rule.ConfiguredServiceChargePerLiter : 0m;
        var serviceAmount = Math.Round(quantity * servicePerLiter, 2, MidpointRounding.AwayFromZero);
        var taxPerLiter = rule.TaxEnabled && rule.TaxCalculationMode == TaxCalculationModes.FixedPerLiter ? rule.TaxPerLiter : 0m;
        var taxAmount = !rule.TaxEnabled ? 0m
            : rule.TaxCalculationMode == TaxCalculationModes.Percentage
                ? Math.Round(taxableBase * rule.TaxRatePercent / 100m, 2, MidpointRounding.AwayFromZero)
                : Math.Round(quantity * rule.TaxPerLiter, 2, MidpointRounding.AwayFromZero);
        return new FuelChargeBreakdown(fuelSubtotal, discount, taxableBase, servicePerLiter, serviceAmount, taxPerLiter, taxAmount,
            taxableBase + serviceAmount + taxAmount);
    }

    public async Task<List<StationFinancialRule>> GetHistoryAsync(int? stationId, int? fuelTypeId, List<int>? visibleStationIds = null)
    {
        var query = _db.StationFinancialRules.AsNoTracking().Include(r => r.Station).Include(r => r.FuelType).AsQueryable();
        if (visibleStationIds is not null) query = query.Where(r => visibleStationIds.Contains(r.StationId));
        if (stationId.HasValue) query = query.Where(r => r.StationId == stationId.Value);
        if (fuelTypeId.HasValue) query = query.Where(r => r.FuelTypeId == fuelTypeId.Value);
        return await query.OrderByDescending(r => r.EffectiveFromUtc).Take(2000).ToListAsync();
    }

    public async Task ApplyAsync(StationFinancialRuleInput input, string actorUserId)
    {
        var stationIds = input.ApplyToAllStations
            ? await _db.Stations.Where(s => s.IsActive).Select(s => s.Id).ToListAsync()
            : input.StationIds.Distinct().ToList();
        if (stationIds.Count == 0 || await _db.Stations.CountAsync(s => stationIds.Contains(s.Id) && s.IsActive) != stationIds.Count)
            throw new InvalidOperationException("Select one or more active stations.");
        if (!await _db.FuelTypes.AnyAsync(f => f.Id == input.FuelTypeId)) throw new InvalidOperationException("Select a valid fuel type.");
        if (input.ServiceChargePerLiter < 0 || input.TaxPerLiter < 0 || input.TaxRatePercent < 0 || input.TaxRatePercent > 100)
            throw new InvalidOperationException("Service charge and tax rates must be within their permitted ranges.");
        if (!TaxCalculationModes.All.Contains(input.TaxCalculationMode, StringComparer.Ordinal))
            throw new InvalidOperationException("Select a supported tax calculation mode.");

        var effectiveFrom = DateTime.SpecifyKind(input.EffectiveFromUtc, DateTimeKind.Utc);
        // Allow a few minutes of slack: the form defaults to "now" at page render and the
        // field has minute precision, so a normal save always arrives slightly in the past.
        // Anything further back would silently rewrite recent configuration history.
        if (effectiveFrom < DateTime.UtcNow.AddMinutes(-5)) throw new InvalidOperationException("Effective date cannot be more than 5 minutes in the past; historical configuration cannot be rewritten.");
        var applied = new List<(int StationId, string Previous)>();
        await using var tx = await _db.Database.BeginTransactionAsync();
        foreach (var stationId in stationIds.OrderBy(x => x))
        {
            var versions = await _db.StationFinancialRules
                .Where(r => r.StationId == stationId && r.FuelTypeId == input.FuelTypeId)
                .OrderBy(r => r.EffectiveFromUtc).ToListAsync();
            if (versions.Any(r => r.EffectiveFromUtc == effectiveFrom))
                throw new InvalidOperationException($"A configuration already exists for station #{stationId} and that effective date. Choose another date.");

            var previous = versions.LastOrDefault(r => r.EffectiveFromUtc < effectiveFrom);
            var next = versions.FirstOrDefault(r => r.EffectiveFromUtc > effectiveFrom);
            var oldDescription = previous is null ? "No prior station-specific rule" :
                $"service enabled={previous.ServiceChargeEnabled}, service/L={previous.ServiceChargePerLiter}, tax enabled={previous.TaxEnabled}, mode={previous.TaxCalculationMode}, tax/L={previous.TaxPerLiter}, tax %={previous.TaxRatePercent}";
            if (previous is not null) previous.EffectiveToUtc = effectiveFrom;

            var row = new StationFinancialRule
            {
                StationId = stationId,
                FuelTypeId = input.FuelTypeId,
                ServiceChargeEnabled = input.ServiceChargeEnabled,
                ServiceChargePerLiter = input.ServiceChargePerLiter,
                TaxEnabled = input.TaxEnabled,
                TaxCalculationMode = input.TaxCalculationMode,
                TaxPerLiter = input.TaxPerLiter,
                TaxRatePercent = input.TaxRatePercent,
                EffectiveFromUtc = effectiveFrom,
                EffectiveToUtc = next?.EffectiveFromUtc,
                CreatedAtUtc = DateTime.UtcNow,
                CreatedByUserId = actorUserId
            };
            _db.StationFinancialRules.Add(row);
            applied.Add((stationId, oldDescription));
        }
        await _db.SaveChangesAsync();
        foreach (var item in applied)
            await _audit.LogAsync(actorUserId, "StationFinancialRule.CreateVersion",
                $"Station #{item.StationId}, fuel type #{input.FuelTypeId}; prior: {item.Previous}; new service enabled={input.ServiceChargeEnabled}, service/L={input.ServiceChargePerLiter}, tax enabled={input.TaxEnabled}, mode={input.TaxCalculationMode}, tax/L={input.TaxPerLiter}, tax %={input.TaxRatePercent}; effective {effectiveFrom:O}.");
        await tx.CommitAsync();
    }
}
