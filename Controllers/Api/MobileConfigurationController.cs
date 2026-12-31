using System.ComponentModel.DataAnnotations;
using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services;
using GasStationSystem.Services.Interfaces;
using GasStationSystem.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Controllers.Api;

public sealed class MobileFinancialRuleRequest
{
    public List<int> StationIds { get; set; } = new();
    public bool ApplyToAllStations { get; set; }
    [Range(1, int.MaxValue)] public int FuelTypeId { get; set; }
    public bool ServiceChargeEnabled { get; set; } = true;
    [Range(0, 100000)] public decimal ServiceChargePerLiter { get; set; }
    public bool TaxEnabled { get; set; }
    [Required] public string TaxCalculationMode { get; set; } = TaxCalculationModes.FixedPerLiter;
    [Range(0, 100000)] public decimal TaxPerLiter { get; set; }
    [Range(0, 100)] public decimal TaxRatePercent { get; set; }
    public DateTime? EffectiveFromUtc { get; set; }
}

public sealed class MobilePriceRequest
{
    [Range(1, int.MaxValue)] public int StationId { get; set; }
    [Range(1, int.MaxValue)] public int FuelTypeId { get; set; }
    [Range(typeof(decimal), "0.01", "999999.99")] public decimal NewPrice { get; set; }
    public DateTime? EffectiveDateUtc { get; set; }
}

public sealed class MobilePaymentMethodRequest
{
    public int? Id { get; set; }
    [Required, StringLength(100)] public string Name { get; set; } = string.Empty;
    [Required] public string Category { get; set; } = "Bank";
    public bool RequiresReference { get; set; }
    public bool IsActive { get; set; } = true;
}

[Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme)]
[Route("api/mobile/config")]
public sealed class MobileConfigurationController : MobileApiBaseController
{
    private readonly IStationFinancialRuleService _rules;
    private readonly IStationPriceService _prices;

    public MobileConfigurationController(ApplicationDbContext db, IStationScopeService scope, IAuditService audit,
        UserManager<ApplicationUser> users, IStationFinancialRuleService rules, IStationPriceService prices)
        : base(db, scope, audit, users)
    {
        _rules = rules;
        _prices = prices;
    }

    [HttpGet("financial")]
    public async Task<IActionResult> Financial([FromQuery] int? stationId, [FromQuery] int? fuelTypeId)
    {
        var station = await ResolveStationFilterAsync(stationId);
        if (station is null) return Forbidden();
        if (station == 0) return BadRequestError("Choose a station to view its financial configuration.");
        var fuel = fuelTypeId ?? await Db.FuelTypes.OrderBy(f => f.Id).Select(f => (int?)f.Id).FirstOrDefaultAsync();
        if (!fuel.HasValue) return BadRequestError("No fuel types are configured.");
        var rule = await _rules.GetApplicableAsync(station.Value, fuel.Value);
        var history = await _rules.GetHistoryAsync(station, fuel, await VisibleStationIdsAsync());
        return Ok(new
        {
            stationId = station.Value, fuelTypeId = fuel.Value,
            current = new
            {
                rule.RuleId, rule.ServiceChargeEnabled, rule.ConfiguredServiceChargePerLiter,
                rule.TaxEnabled, rule.TaxCalculationMode, rule.TaxPerLiter, rule.TaxRatePercent
            },
            history = history.Take(50).Select(ProjectRule)
        });
    }

    [HttpGet("financial/history")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator + "," + Roles.Auditor + "," + Roles.TradeOfficeController)]
    public async Task<IActionResult> FinancialHistory([FromQuery] int? stationId, [FromQuery] int? fuelTypeId)
    {
        var visible = await VisibleStationIdsAsync();
        if (stationId is > 0 && visible is not null && !visible.Contains(stationId.Value)) return Forbidden();
        var rows = await _rules.GetHistoryAsync(stationId, fuelTypeId, visible);
        return Ok(rows.Take(500).Select(ProjectRule));
    }

    [HttpPost("financial")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator)]
    public async Task<IActionResult> SaveFinancial([FromBody] MobileFinancialRuleRequest request)
    {
        if (!TaxCalculationModes.All.Contains(request.TaxCalculationMode, StringComparer.Ordinal))
            return BadRequestError("Choose a valid tax calculation mode.");
        if (request.TaxCalculationMode == TaxCalculationModes.FixedPerLiter && request.TaxRatePercent != 0)
            return BadRequestError("Percentage rate is only used in percentage mode.");
        if (request.TaxCalculationMode == TaxCalculationModes.Percentage && request.TaxPerLiter != 0)
            return BadRequestError("Per-liter value is only used in fixed-per-liter mode.");
        if (!request.ApplyToAllStations && request.StationIds.Count == 0)
            return BadRequestError("Select at least one station.");
        var stationIds = request.ApplyToAllStations
            ? await Db.Stations.Where(s => s.IsActive).Select(s => s.Id).ToListAsync()
            : request.StationIds.Distinct().ToList();
        var validIds = await Db.Stations.Where(s => stationIds.Contains(s.Id)).Select(s => s.Id).ToListAsync();
        if (validIds.Count != stationIds.Count) return BadRequestError("One or more selected stations do not exist.");
        if (!await Db.FuelTypes.AnyAsync(f => f.Id == request.FuelTypeId)) return BadRequestError("Select a valid fuel type.");

        var input = new StationFinancialRuleInput
        {
            StationIds = validIds,
            FuelTypeId = request.FuelTypeId,
            ServiceChargeEnabled = request.ServiceChargeEnabled,
            ServiceChargePerLiter = request.ServiceChargePerLiter,
            TaxEnabled = request.TaxEnabled,
            TaxCalculationMode = request.TaxCalculationMode,
            TaxPerLiter = request.TaxPerLiter,
            TaxRatePercent = request.TaxRatePercent,
            EffectiveFromUtc = (request.EffectiveFromUtc ?? DateTime.UtcNow).ToUniversalTime(),
            ApplyToAllStations = request.ApplyToAllStations
        };
        try
        {
            await _rules.ApplyAsync(input, CurrentUserId);
            await WriteAuditAsync("Mobile.FinancialConfig.Save",
                $"Stations {string.Join(',', validIds)}; fuel #{request.FuelTypeId}; service={request.ServiceChargeEnabled}/{request.ServiceChargePerLiter}; tax={request.TaxEnabled}/{request.TaxCalculationMode}/{request.TaxPerLiter}/{request.TaxRatePercent}; effective={input.EffectiveFromUtc:O}.");
            return Ok(new { savedStationCount = validIds.Count, effectiveFromUtc = input.EffectiveFromUtc });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequestError(ex.Message);
        }
    }

    [HttpGet("prices")]
    public async Task<IActionResult> Prices([FromQuery] int? stationId)
    {
        var station = await ResolveStationFilterAsync(stationId);
        if (station is null) return Forbidden();
        if (station == 0) return BadRequestError("Choose a station to view prices.");
        var rows = new List<object>();
        foreach (var fuel in await Db.FuelTypes.OrderBy(f => f.Name).ToListAsync())
            rows.Add(new { fuelTypeId = fuel.Id, fuelType = fuel.Name, pricePerLiter = await _prices.GetCurrentPriceAsync(station.Value, fuel.Id) });
        return Ok(new { stationId = station.Value, prices = rows });
    }

    [HttpGet("prices/history")]
    public async Task<IActionResult> PriceHistory([FromQuery] int stationId, [FromQuery] int fuelTypeId)
    {
        if (!await CanAccessStationAsync(stationId)) return Forbidden();
        var rows = await _prices.GetPriceHistoryAsync(stationId, fuelTypeId);
        return Ok(rows.Select(p => new { p.Id, p.StationId, p.FuelTypeId, p.NewPrice, p.EffectiveDate, p.ChangedByUserId }));
    }

    [HttpPost("prices")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator)]
    public async Task<IActionResult> SavePrice([FromBody] MobilePriceRequest request)
    {
        if (!await CanAccessStationAsync(request.StationId)) return Forbidden();
        if (!await Db.FuelTypes.AnyAsync(f => f.Id == request.FuelTypeId)) return BadRequestError("Select a valid fuel type.");
        var effective = (request.EffectiveDateUtc ?? DateTime.UtcNow).ToUniversalTime();
        var price = await _prices.SetPriceAsync(request.StationId, request.FuelTypeId, request.NewPrice, effective, CurrentUserId);
        await WriteAuditAsync("Mobile.Price.Set", $"Station #{request.StationId}; fuel #{request.FuelTypeId}; new price {request.NewPrice}; effective {effective:O}.");
        return Ok(new { price.Id, price.StationId, price.FuelTypeId, price.NewPrice, price.EffectiveDate });
    }

    [HttpGet("payment-methods/all")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator)]
    public async Task<IActionResult> AllPaymentMethods() =>
        Ok(await Db.ConfiguredPaymentMethods.OrderBy(p => p.Name)
            .Select(p => new { p.Id, p.Name, p.Category, p.RequiresReference, p.IsActive, p.UpdatedAt }).ToListAsync());

    [HttpPost("payment-methods")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator)]
    public async Task<IActionResult> SavePaymentMethod([FromBody] MobilePaymentMethodRequest request)
    {
        var name = request.Name.Trim();
        if (name.Length is < 2 or > 100) return BadRequestError("Payment method name must be 2–100 characters.");
        if (request.Category is not ("Bank" or "Mobile" or "Cash" or "Other")) return BadRequestError("Category must be Bank, Mobile, Cash, or Other.");
        var method = request.Id.HasValue ? await Db.ConfiguredPaymentMethods.FindAsync(request.Id.Value) : null;
        if (request.Id.HasValue && method is null) return NotFound();
        if (method is null)
        {
            method = new ConfiguredPaymentMethod();
            Db.ConfiguredPaymentMethods.Add(method);
        }
        method.Name = name;
        method.Category = request.Category;
        method.RequiresReference = request.RequiresReference;
        method.IsActive = request.IsActive;
        method.UpdatedAt = DateTime.UtcNow;
        method.UpdatedByUserId = CurrentUserId;
        try { await Db.SaveChangesAsync(); }
        catch (DbUpdateException) { return ConflictError("Payment method name already exists."); }
        await WriteAuditAsync("Mobile.PaymentMethod.Save", $"#{method.Id} {method.Name}/{method.Category}/reference={method.RequiresReference}/active={method.IsActive}.");
        return Ok(new { method.Id, method.Name, method.Category, method.RequiresReference, method.IsActive });
    }

    [HttpPost("payment-methods/{id:int}/toggle")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator)]
    public async Task<IActionResult> TogglePaymentMethod(int id)
    {
        var method = await Db.ConfiguredPaymentMethods.FindAsync(id);
        if (method is null) return NotFound();
        method.IsActive = !method.IsActive;
        method.UpdatedAt = DateTime.UtcNow;
        method.UpdatedByUserId = CurrentUserId;
        await Db.SaveChangesAsync();
        await WriteAuditAsync("Mobile.PaymentMethod.Toggle", $"{method.Name} active={method.IsActive}.");
        return Ok(new { method.Id, method.IsActive });
    }

    private static object ProjectRule(StationFinancialRule r) => new
    {
        r.Id, r.StationId, stationName = r.Station?.Name, r.FuelTypeId, fuelType = r.FuelType?.Name,
        r.ServiceChargeEnabled, r.ServiceChargePerLiter, r.TaxEnabled, r.TaxCalculationMode,
        r.TaxPerLiter, r.TaxRatePercent, r.EffectiveFromUtc, r.EffectiveToUtc, r.CreatedAtUtc, r.CreatedByUserId
    };
}
