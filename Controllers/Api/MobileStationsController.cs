using System.ComponentModel.DataAnnotations;
using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services;
using GasStationSystem.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Controllers.Api;

public sealed class MobileStationRequest
{
    [Required, StringLength(150)] public string Name { get; set; } = string.Empty;
    [StringLength(20)] public string? StationCode { get; set; }
    [StringLength(100)] public string? Region { get; set; }
    [StringLength(100)] public string? City { get; set; }
    [StringLength(250)] public string? Address { get; set; }
    [StringLength(50)] public string? Phone { get; set; }
    [StringLength(150), EmailAddress] public string? Email { get; set; }
    [Range(-90, 90)] public decimal? Latitude { get; set; }
    [Range(-180, 180)] public decimal? Longitude { get; set; }
    [Range(0, 100)] public decimal TaxRatePercent { get; set; }
}

public sealed class MobileAssignManagerRequest
{
    public string? ManagerUserId { get; set; }
}

public sealed class MobileAddTankRequest
{
    [Range(1, int.MaxValue)] public int FuelTypeId { get; set; }
    [Required, StringLength(50)] public string TankCode { get; set; } = string.Empty;
    [Range(typeof(decimal), "0.01", "9999999999999999.99")] public decimal Capacity { get; set; }
    [Range(typeof(decimal), "0", "9999999999999999.99")] public decimal LowStockThreshold { get; set; } = 500;
}

[Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme)]
[Route("api/mobile/stations")]
public sealed class MobileStationsController : MobileApiBaseController
{
    private readonly IStationPriceService _prices;

    public MobileStationsController(ApplicationDbContext db, IStationScopeService scope, IAuditService audit,
        UserManager<ApplicationUser> users, IStationPriceService prices) : base(db, scope, audit, users)
    {
        _prices = prices;
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] bool includeInactive = true)
    {
        var visible = await VisibleStationIdsAsync();
        var query = Db.Stations.AsNoTracking().AsQueryable();
        if (visible is not null) query = query.Where(s => visible.Contains(s.Id));
        if (!includeInactive) query = query.Where(s => s.IsActive);

        var stations = await query.OrderBy(s => s.Name).Select(s => new
        {
            s.Id, s.Name, s.StationCode, s.Region, s.City, s.Address, s.Phone, s.Email,
            s.Latitude, s.Longitude, s.TaxRatePercent, s.IsActive, s.CreatedAt,
            managerName = s.Manager != null ? s.Manager.FullName : null,
            dispenserCount = s.Pumps.Count,
            tankCount = s.Tanks.Count,
            currentStock = s.Tanks.Sum(t => t.CurrentLevel),
            capacity = s.Tanks.Sum(t => t.Capacity),
            operationalDispensers = s.Pumps.Count(p => p.IsOperational)
        }).ToListAsync();

        var ids = stations.Select(s => s.Id).ToList();
        var today = DateTime.UtcNow.Date;
        var aggregates = await Db.FuelTransactions.AsNoTracking().Where(t => ids.Contains(t.StationId))
            .GroupBy(t => t.StationId)
            .Select(g => new
            {
                StationId = g.Key,
                TransactionCount = g.Count(),
                Volume = g.Sum(t => t.Quantity),
                Revenue = g.Sum(t => t.Quantity * t.UnitPrice - t.DiscountAmount + t.ServiceChargeAmount + t.TaxAmount)
            }).ToListAsync();
        var todayAggregates = await Db.FuelTransactions.AsNoTracking().Where(t => ids.Contains(t.StationId) && t.TransactionDate >= today)
            .GroupBy(t => t.StationId)
            .Select(g => new { StationId = g.Key, Count = g.Count(), Revenue = g.Sum(t => t.Quantity * t.UnitPrice - t.DiscountAmount + t.ServiceChargeAmount + t.TaxAmount) })
            .ToListAsync();

        return Ok(stations.Select(s => new
        {
            s.Id, s.Name, s.StationCode, s.Region, s.City, s.Address, s.Phone, s.Email, s.Latitude, s.Longitude,
            s.TaxRatePercent, s.IsActive, s.CreatedAt, s.managerName, s.dispenserCount, s.tankCount,
            s.currentStock, s.capacity, s.operationalDispensers,
            transactionCount = aggregates.FirstOrDefault(a => a.StationId == s.Id)?.TransactionCount ?? 0,
            totalVolume = aggregates.FirstOrDefault(a => a.StationId == s.Id)?.Volume ?? 0m,
            totalRevenue = aggregates.FirstOrDefault(a => a.StationId == s.Id)?.Revenue ?? 0m,
            todayTransactions = todayAggregates.FirstOrDefault(a => a.StationId == s.Id)?.Count ?? 0,
            todayRevenue = todayAggregates.FirstOrDefault(a => a.StationId == s.Id)?.Revenue ?? 0m
        }));
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Details(int id)
    {
        if (!await CanAccessStationAsync(id)) return Forbidden();
        var station = await Db.Stations.AsNoTracking()
            .Include(s => s.Manager)
            .Include(s => s.Tanks).ThenInclude(t => t.FuelType)
            .Include(s => s.Pumps).ThenInclude(p => p.Tank).ThenInclude(t => t!.FuelType)
            .SingleOrDefaultAsync(s => s.Id == id);
        if (station is null) return NotFound();

        var fuelTypes = await Db.FuelTypes.AsNoTracking().ToListAsync();
        var prices = new List<object>();
        foreach (var fuel in fuelTypes)
            prices.Add(new { fuelTypeId = fuel.Id, fuelType = fuel.Name, pricePerLiter = await _prices.GetCurrentPriceAsync(id, fuel.Id) });

        var stamp = await Db.DocumentStamps.AsNoTracking().FirstOrDefaultAsync(s => s.StationId == id && !s.IsTradeOfficeStamp);
        var deliveries = await Db.FuelPurchases.AsNoTracking().Where(p => p.Tank!.StationId == id)
            .OrderByDescending(p => p.DeliveryDate).Take(10)
            .Select(p => new { p.Id, p.QuantityDelivered, p.CostPerUnit, p.SupplierName, p.DeliveryDate, p.PreviousTankLevel, p.NewTankLevel, tankCode = p.Tank!.TankCode })
            .ToListAsync();
        var recentTransactions = await Db.FuelTransactions.AsNoTracking().Where(t => t.StationId == id)
            .OrderByDescending(t => t.TransactionDate).Take(10)
            .Select(t => new { t.Id, t.ReceiptNumber, t.TransactionDate, t.Quantity, t.UnitPrice, plate = t.Vehicle!.PlateNumber, fuel = t.FuelType!.Name })
            .ToListAsync();

        return Ok(new
        {
            station.Id, station.Name, station.StationCode, station.Region, station.City, station.Address,
            station.Phone, station.Email, station.Latitude, station.Longitude, station.TaxRatePercent, station.IsActive, station.CreatedAt,
            manager = station.Manager is null ? null : new { station.Manager.Id, station.Manager.FullName, station.Manager.Email, station.Manager.PhoneNumber },
            tanks = station.Tanks.OrderBy(t => t.TankCode).Select(t => new
            {
                t.Id, t.TankCode, t.FuelTypeId, fuelType = t.FuelType?.Name, t.Capacity, t.CurrentLevel, t.LowStockThreshold,
                isBelowThreshold = t.IsBelowThreshold, status = t.IsBelowThreshold ? "Low" : "Normal"
            }),
            dispensers = station.Pumps.OrderBy(p => p.PumpCode).Select(p => new
            {
                p.Id, code = p.PumpCode, p.TankId, tankCode = p.Tank?.TankCode, fuelType = p.Tank?.FuelType?.Name, p.IsOperational
            }),
            prices,
            stamp = stamp is null ? null : new { stamp.Id, stamp.ImageUrl, stamp.WidthPx, stamp.LeftPercent, stamp.TopPercent, stamp.IsActive },
            deliveries,
            recentTransactions
        });
    }

    [HttpPost]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator + "," + Roles.TradeOfficeController)]
    public async Task<IActionResult> Create([FromBody] MobileStationRequest request)
    {
        await using var transaction = await Db.Database.BeginTransactionAsync();
        var station = new Station
        {
            Name = request.Name.Trim(),
            StationCode = Normalize(request.StationCode),
            Region = Normalize(request.Region),
            City = Normalize(request.City),
            Address = Normalize(request.Address),
            Phone = Normalize(request.Phone),
            Email = Normalize(request.Email),
            Latitude = request.Latitude,
            Longitude = request.Longitude,
            TaxRatePercent = request.TaxRatePercent,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        Db.Stations.Add(station);
        await Db.SaveChangesAsync();
        if (IsTradeOffice)
        {
            Db.AdminStationAssignments.Add(new AdminStationAssignment
            {
                UserId = CurrentUserId, StationId = station.Id, AssignedByUserId = CurrentUserId
            });
            await Db.SaveChangesAsync();
        }
        await WriteAuditAsync("Mobile.Station.Create", $"Station #{station.Id} '{station.Name}' created from the mobile app.");
        await transaction.CommitAsync();
        return Created($"/api/mobile/stations/{station.Id}", new { station.Id, station.Name });
    }

    [HttpPut("{id:int}")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator + "," + Roles.TradeOfficeController)]
    public async Task<IActionResult> Update(int id, [FromBody] MobileStationRequest request)
    {
        if (!await CanAccessStationAsync(id)) return Forbidden();
        var station = await Db.Stations.FindAsync(id);
        if (station is null) return NotFound();
        station.Name = request.Name.Trim();
        station.StationCode = Normalize(request.StationCode);
        station.Region = Normalize(request.Region);
        station.City = Normalize(request.City);
        station.Address = Normalize(request.Address);
        station.Phone = Normalize(request.Phone);
        station.Email = Normalize(request.Email);
        station.Latitude = request.Latitude;
        station.Longitude = request.Longitude;
        if (IsSuperAdmin) station.TaxRatePercent = request.TaxRatePercent;
        await Db.SaveChangesAsync();
        await WriteAuditAsync("Mobile.Station.Update", $"Station #{id} updated from the mobile app.");
        return Ok(new { station.Id, station.Name });
    }

    [HttpPost("{id:int}/toggle-active")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator)]
    public async Task<IActionResult> ToggleActive(int id)
    {
        var station = await Db.Stations.FindAsync(id);
        if (station is null) return NotFound();
        station.IsActive = !station.IsActive;
        await Db.SaveChangesAsync();
        await WriteAuditAsync("Mobile.Station.ToggleActive", $"Station #{id} active={station.IsActive}.");
        return Ok(new { station.Id, station.IsActive });
    }

    [HttpDelete("{id:int}")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator)]
    public async Task<IActionResult> Delete(int id)
    {
        var station = await Db.Stations.FindAsync(id);
        if (station is null) return NotFound();
        var hasData = await Db.FuelTransactions.AnyAsync(t => t.StationId == id)
                      || await Db.FuelPurchases.AnyAsync(p => p.Tank!.StationId == id)
                      || await Db.StationFuelPrices.AnyAsync(p => p.StationId == id);
        if (hasData) return ConflictError("This station has operational history and cannot be deleted. Deactivate it instead.");
        Db.Stations.Remove(station);
        await Db.SaveChangesAsync();
        await WriteAuditAsync("Mobile.Station.Delete", $"Station #{id} '{station.Name}' deleted from the mobile app.");
        return NoContent();
    }

    [HttpPost("{id:int}/manager")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator)]
    public async Task<IActionResult> AssignManager(int id, [FromBody] MobileAssignManagerRequest request)
    {
        var station = await Db.Stations.FindAsync(id);
        if (station is null) return NotFound();
        ApplicationUser? manager = null;
        if (!string.IsNullOrWhiteSpace(request.ManagerUserId))
        {
            manager = await Db.Users.FindAsync(request.ManagerUserId);
            if (manager is null) return BadRequestError("Select a valid station administrator account.");
            var roles = await Users.GetRolesAsync(manager);
            if (!roles.Contains(Roles.StationManager, StringComparer.Ordinal) && !roles.Contains(Roles.Operator, StringComparer.Ordinal))
                return BadRequestError("The selected user does not hold a station administrator or operator role.");
            manager.StationId = id;
        }
        station.ManagerUserId = manager?.Id;
        await Db.SaveChangesAsync();
        await WriteAuditAsync("Mobile.Station.AssignManager", $"Station #{id}; manager={manager?.Id ?? "none"}.");
        return Ok(new { station.Id, manager = manager is null ? null : new { manager.Id, manager.FullName } });
    }

    [HttpPost("{id:int}/tanks")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator)]
    public async Task<IActionResult> AddTank(int id, [FromBody] MobileAddTankRequest request)
    {
        if (!await CanAccessStationAsync(id)) return Forbidden();
        if (!await Db.FuelTypes.AnyAsync(f => f.Id == request.FuelTypeId)) return BadRequestError("Select a valid fuel type.");
        if (await Db.Tanks.AnyAsync(t => t.StationId == id && t.TankCode == request.TankCode.Trim()))
            return ConflictError("That tank code already exists at this station.");
        var tank = new Tank
        {
            StationId = id, FuelTypeId = request.FuelTypeId, TankCode = request.TankCode.Trim(),
            Capacity = request.Capacity, CurrentLevel = 0, LowStockThreshold = request.LowStockThreshold
        };
        Db.Tanks.Add(tank);
        await Db.SaveChangesAsync();
        await WriteAuditAsync("Mobile.Tank.Create", $"Tank {tank.TankCode} added to station #{id}; capacity={tank.Capacity}.");
        return Created($"/api/mobile/stations/{id}", new { tank.Id, tank.TankCode, tank.Capacity });
    }

    [HttpGet("{id:int}/stamp")]
    public async Task<IActionResult> Stamp(int id)
    {
        if (!await CanAccessStationAsync(id)) return Forbidden();
        var stamp = await Db.DocumentStamps.AsNoTracking().FirstOrDefaultAsync(s => s.StationId == id && !s.IsTradeOfficeStamp);
        if (stamp is null) return NotFound(new { error = "No station stamp is configured." });
        var layouts = await Db.StampDocumentLayouts.AsNoTracking().Where(l => l.DocumentStampId == stamp.Id).ToListAsync();
        return Ok(new { stamp.Id, stamp.ImageUrl, stamp.WidthPx, stamp.LeftPercent, stamp.TopPercent, stamp.IsActive, stamp.IncludeOnOverrideRequests, layouts });
    }

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
