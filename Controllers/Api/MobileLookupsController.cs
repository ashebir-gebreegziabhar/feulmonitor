using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services;
using GasStationSystem.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Controllers.Api;

/// <summary>Reference data the mobile app needs to render forms after login.</summary>
[ApiController]
[Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme)]
[Route("api/mobile")]
public sealed class MobileLookupsController : MobileApiBaseController
{
    private readonly IStationPriceService _prices;

    public MobileLookupsController(ApplicationDbContext db, IStationScopeService scope, IAuditService audit,
        UserManager<ApplicationUser> users, IStationPriceService prices) : base(db, scope, audit, users)
    {
        _prices = prices;
    }

    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme), HttpGet("bootstrap")]
    public async Task<IActionResult> Bootstrap()
    {
        var user = await LoadCurrentUserAsync();
        if (user is null) return Unauthorized();
        var roles = await Users.GetRolesAsync(user);
        var visible = await VisibleStationIdsAsync();

        var stationsQuery = Db.Stations.Where(s => s.IsActive);
        if (visible is not null) stationsQuery = stationsQuery.Where(s => visible.Contains(s.Id));
        var stations = await stationsQuery.OrderBy(s => s.Name)
            .Select(s => new { s.Id, s.Name, s.StationCode, s.City, s.Region, s.Latitude, s.Longitude })
            .ToListAsync();

        var fuelTypes = await Db.FuelTypes.OrderBy(f => f.Name)
            .Select(f => new { f.Id, f.Name, f.Unit, f.PricePerUnit }).ToListAsync();
        var categories = await Db.VehicleCategories.Where(c => c.IsActive).OrderBy(c => c.Name)
            .Select(c => new { c.Id, c.Name, c.RestrictionDurationHours }).ToListAsync();
        var paymentMethods = await Db.ConfiguredPaymentMethods.Where(p => p.IsActive).OrderBy(p => p.Name)
            .Select(p => new { p.Id, p.Name, p.Category, p.RequiresReference }).ToListAsync();

        var stationPrices = new List<object>();
        foreach (var station in stations)
        foreach (var fuel in fuelTypes)
        {
            var price = await _prices.GetCurrentPriceAsync(station.Id, fuel.Id);
            stationPrices.Add(new { stationId = station.Id, fuelTypeId = fuel.Id, pricePerLiter = price });
        }

        return Ok(new
        {
            serverTimeUtc = DateTime.UtcNow,
            user = new { user.Id, user.FullName, user.UserName, user.Email, user.PhoneNumber, stationId = user.StationId, roles },
            stations,
            fuelTypes,
            vehicleCategories = categories,
            paymentMethods,
            stationPrices,
            standardRestrictionHours = new[] { 24, 48, 72, 168, 360 }
        });
    }

    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme), HttpGet("fuel-types")]
    public async Task<IActionResult> FuelTypes() =>
        Ok(await Db.FuelTypes.OrderBy(f => f.Name).Select(f => new { f.Id, f.Name, f.Unit, f.PricePerUnit }).ToListAsync());

    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme), HttpGet("vehicle-categories")]
    public async Task<IActionResult> VehicleCategories() =>
        Ok(await Db.VehicleCategories.OrderBy(c => c.Name).Select(c => new { c.Id, c.Name, c.RestrictionDurationHours, c.IsActive }).ToListAsync());

    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme), HttpGet("payment-methods")]
    public async Task<IActionResult> PaymentMethods() =>
        Ok(await Db.ConfiguredPaymentMethods.Where(p => p.IsActive).OrderBy(p => p.Name)
            .Select(p => new { p.Id, p.Name, p.Category, p.RequiresReference }).ToListAsync());
}
