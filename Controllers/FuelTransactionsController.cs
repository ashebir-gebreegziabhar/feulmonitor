using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using GasStationSystem.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GasStationSystem.Controllers;

[Authorize(Roles = "Operator")]
public class FuelTransactionsController : Controller
{
    private readonly ApplicationDbContext _db;
    private readonly IRefillRestrictionService _restriction;
    private readonly IStationPriceService _prices;
    private readonly IStationFinancialRuleService _financialRules;
    private readonly IRefillThresholdService _thresholds;
    private readonly IStationScopeService _stationScope;
    private readonly IVehicleManagementService _vehicleManagement;
    private readonly IBillingService _billing;
    private readonly IAuditService _audit;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IDataProtector _nationalIdProtector;

    public FuelTransactionsController(
        ApplicationDbContext db,
        IRefillRestrictionService restriction,
        IStationPriceService prices,
        IStationFinancialRuleService financialRules,
        IRefillThresholdService thresholds,
        IStationScopeService stationScope,
        IVehicleManagementService vehicleManagement,
        IBillingService billing,
        IAuditService audit,
        UserManager<ApplicationUser> userManager,
        IDataProtectionProvider protectionProvider)
    {
        _db = db;
        _restriction = restriction;
        _prices = prices;
        _financialRules = financialRules;
        _thresholds = thresholds;
        _stationScope = stationScope;
        _vehicleManagement = vehicleManagement;
        _billing = billing;
        _audit = audit;
        _userManager = userManager;
        _nationalIdProtector = protectionProvider.CreateProtector("GasStationSystem.Vehicle.FaydaNumber.v1");
    }

    // GET: /FuelTransactions/Search — the plate-number entry screen operators use first.
    // When ?q= is supplied (e.g. after a RegisterVehicle redirect) the plate is pre-filled.
    [HttpGet]
    public IActionResult Search(string? q)
    {
        return View(new PlateSearchViewModel { PlateNumber = q ?? string.Empty });
    }

    // POST: /FuelTransactions/Search — runs the Module 5 eligibility check.
    // Feature 1: if the vehicle is not found the operator is offered a quick-register
    // panel on the same page instead of a plain error message.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Search(PlateSearchViewModel model)
    {
        if (!ModelState.IsValid) return View(model);

        var result = await _restriction.CheckEligibilityAsync(model.PlateNumber, _userManager.GetUserId(User));

        if (result.Vehicle is null)
        {
            // Vehicle not found — show the quick-registration panel inline.
            ViewBag.ShowRegisterPanel = true;
            ViewBag.NotFoundPlate    = model.PlateNumber.Trim().ToUpperInvariant();
            ViewBag.FuelTypes        = await _db.FuelTypes.ToListAsync();
            ViewBag.VehicleCategories = await _db.VehicleCategories.Where(c => c.IsActive).OrderBy(c => c.Name).ToListAsync();
            return View(model);
        }

        // Feature 5/6: Station Administrators/Operators only sell from their assigned station(s).
        var visibleStationIds = await _stationScope.GetVisibleStationIdsAsync(User);
        var stationsQuery = _db.Stations.Where(s => s.IsActive);
        if (visibleStationIds is not null) stationsQuery = stationsQuery.Where(s => visibleStationIds.Contains(s.Id));

        var saleViewModel = new FuelSaleViewModel
        {
            PlateNumber = result.Vehicle.PlateNumber,
            IsAllowed = result.IsAllowed,
            EligibilityMessage = result.Message,
            VehicleId = result.Vehicle.Id,
            OwnerName = result.Vehicle.OwnerName,
            VehicleTypeDisplay = result.Vehicle.VehicleType,
            MaximumFuelLimit = result.Vehicle.MaximumFuelLimit,
            Stations = await stationsQuery.Select(s => new StationOption(s.Id, s.Name)).ToListAsync(),
            FuelTypes = await _db.FuelTypes
                .Select(f => new FuelTypeOption(f.Id, f.Name, f.PricePerUnit)).ToListAsync(),
            PaymentMethods = await _db.ConfiguredPaymentMethods.Where(p => p.IsActive).OrderBy(p => p.Name).ToListAsync()
        };

        return View("Create", saleViewModel);
    }

    // GET: /FuelTransactions/GetDespensers?stationId=1 — AJAX helper to populate the despensor dropdown.
    [HttpGet]
    public async Task<IActionResult> GetDespensers(int stationId)
    {
        if (!await _stationScope.CanAccessStationAsync(User, stationId)) return Forbid();
        var pumps = await _db.Pumps
            .Where(p => p.StationId == stationId && p.IsOperational)
            .Select(p => new PumpOption(p.Id, p.PumpCode))
            .ToListAsync();

        return Json(pumps);
    }

    // GET: /FuelTransactions/GetPrice?stationId=1&fuelTypeId=2 — AJAX helper showing the
    // station's current price (Feature 2) before the operator submits the sale.
    [HttpGet]
    public async Task<IActionResult> GetPrice(int stationId, int fuelTypeId)
    {
        if (!await _stationScope.CanAccessStationAsync(User, stationId)) return Forbid();
        var price = await _prices.GetCurrentPriceAsync(stationId, fuelTypeId);
        return Json(new { price });
    }

    [HttpGet]
    public async Task<IActionResult> GetChargeRule(int stationId, int fuelTypeId)
    {
        if (!await _stationScope.CanAccessStationAsync(User, stationId)) return Forbid();
        if (!await _db.FuelTypes.AnyAsync(f => f.Id == fuelTypeId)) return BadRequest();
        var rule = await _financialRules.GetApplicableAsync(stationId, fuelTypeId);
        return Json(new { serviceChargeEnabled = rule.ServiceChargeEnabled,
            configuredServiceChargePerLiter = rule.ConfiguredServiceChargePerLiter,
            serviceChargePerLiter = rule.ServiceChargeEnabled ? rule.ConfiguredServiceChargePerLiter : 0m,
            taxEnabled = rule.TaxEnabled, taxCalculationMode = rule.TaxCalculationMode,
            taxPerLiter = rule.TaxEnabled && rule.TaxCalculationMode == TaxCalculationModes.FixedPerLiter ? rule.TaxPerLiter : 0m,
            taxRatePercent = rule.TaxEnabled && rule.TaxCalculationMode == TaxCalculationModes.Percentage ? rule.TaxRatePercent : 0m });
    }

    // Re-fills the Stations/FuelTypes dropdown lists — needed every time Create() redisplays
    // the form after a validation or business-rule failure, since those lists are never
    // posted back by the browser (only the selected StationId/FuelTypeId values are).
    private async Task RepopulateDropdownsAsync(FuelSaleViewModel model)
    {
        var visibleStationIds = await _stationScope.GetVisibleStationIdsAsync(User);
        var stationsQuery = _db.Stations.Where(s => s.IsActive);
        if (visibleStationIds is not null) stationsQuery = stationsQuery.Where(s => visibleStationIds.Contains(s.Id));

        model.Stations = await stationsQuery.Select(s => new StationOption(s.Id, s.Name)).ToListAsync();
        model.FuelTypes = await _db.FuelTypes.Select(f => new FuelTypeOption(f.Id, f.Name, f.PricePerUnit)).ToListAsync();
        model.PaymentMethods = await _db.ConfiguredPaymentMethods.Where(p => p.IsActive).OrderBy(p => p.Name).ToListAsync();
    }

    // POST: /FuelTransactions/Create — records the sale. Re-checks eligibility server-side
    // so a blocked refill can never be forced through by tampering with the submitted form.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(FuelSaleViewModel model)
    {
        if (!await _stationScope.CanAccessStationAsync(User, model.StationId))
        {
            return Forbid();
        }

        // Serialize concurrent refill attempts for the same vehicle across all app instances.
        // A transaction-scoped PostgreSQL advisory lock is released automatically on commit/rollback.
        await using var saleDbTransaction = await _db.Database.BeginTransactionAsync();
        var lockVehicleId = await _db.Vehicles.Where(v => v.PlateNumber.ToUpper() == model.PlateNumber.Trim().ToUpper())
            .Select(v => (int?)v.Id).FirstOrDefaultAsync();
        if (lockVehicleId.HasValue)
        {
            var connection = _db.Database.GetDbConnection();
            await using var lockCommand = connection.CreateCommand();
            lockCommand.Transaction = saleDbTransaction.GetDbTransaction();
            lockCommand.CommandText = "SELECT pg_advisory_xact_lock(73120, @vehicleId)";
            var lockParameter = lockCommand.CreateParameter();
            lockParameter.ParameterName = "vehicleId";
            lockParameter.Value = lockVehicleId.Value;
            lockCommand.Parameters.Add(lockParameter);
            await lockCommand.ExecuteScalarAsync();
        }

        var eligibility = await _restriction.CheckEligibilityAsync(model.PlateNumber, _userManager.GetUserId(User));

        if (!eligibility.IsAllowed || eligibility.Vehicle is null)
        {
            await saleDbTransaction.CommitAsync();
            TempData["Error"] = "This vehicle is not currently eligible to refuel. " + eligibility.Message;
            return RedirectToAction(nameof(Search));
        }

        if (model.StationId == 0) ModelState.AddModelError(nameof(model.StationId), "Select a station.");
        if (model.PumpId == 0) ModelState.AddModelError(nameof(model.PumpId), "Select a despensor.");
        else if (!await _db.Pumps.AnyAsync(p => p.Id == model.PumpId && p.StationId == model.StationId && p.IsOperational)) ModelState.AddModelError(nameof(model.PumpId), "Select an active despensor assigned to this station.");
        if (model.FuelTypeId == 0) ModelState.AddModelError(nameof(model.FuelTypeId), "Select a fuel type.");
        var selectedPayment = await _db.ConfiguredPaymentMethods.FirstOrDefaultAsync(p => p.Id == model.ConfiguredPaymentMethodId && p.IsActive);
        if (selectedPayment is null) ModelState.AddModelError(nameof(model.ConfiguredPaymentMethodId), "Select an active payment method.");
        else if (selectedPayment.RequiresReference && string.IsNullOrWhiteSpace(model.PaymentReference)) ModelState.AddModelError(nameof(model.PaymentReference), "A payment confirmation/reference is required for this payment method.");
        if (model.PaymentReference?.Length > 150 || model.PaymentRemarks?.Length > 500) ModelState.AddModelError(string.Empty, "Payment reference/remarks exceed permitted length.");
        if (model.DiscountAmount < 0) ModelState.AddModelError(nameof(model.DiscountAmount), "Discount cannot be negative.");
        else if (model.StationId > 0 && model.FuelTypeId > 0 && model.Quantity > 0 && model.DiscountAmount > model.Quantity * await _prices.GetCurrentPriceAsync(model.StationId, model.FuelTypeId)) ModelState.AddModelError(nameof(model.DiscountAmount), "Discount cannot exceed the fuel subtotal.");

        if (!ModelState.IsValid)
        {
            await saleDbTransaction.CommitAsync();
            model.IsAllowed = true;
            model.VehicleId = eligibility.Vehicle.Id;
            await RepopulateDropdownsAsync(model);
            return View(model);
        }

        var pump = await _db.Pumps.Include(p => p.Tank).FirstOrDefaultAsync(p => p.Id == model.PumpId);
        if (pump?.Tank is null)
        {
            await saleDbTransaction.CommitAsync();
            ModelState.AddModelError(string.Empty, "Selected despensor has no tank configured.");
            model.IsAllowed = true;
            model.VehicleId = eligibility.Vehicle.Id;
            await RepopulateDropdownsAsync(model);
            return View(model);
        }

        // Feature 3: configurable tank refill threshold check.
        var thresholdCheck = await _thresholds.EvaluateAsync(eligibility.Vehicle, pump.Tank, model.Quantity);
        if (!thresholdCheck.IsAllowed)
        {
            await saleDbTransaction.CommitAsync();
            ModelState.AddModelError(string.Empty, thresholdCheck.WarningMessage ?? "This refill exceeds a configured threshold.");
            model.IsAllowed = true;
            model.VehicleId = eligibility.Vehicle.Id;
            await RepopulateDropdownsAsync(model);
            return View(model);
        }

        var userId = _userManager.GetUserId(User)!;

        // Feature 2: always charge the station's own current price, not a global default.
        var unitPrice = await _prices.GetCurrentPriceAsync(model.StationId, model.FuelTypeId);
        var chargeRule = await _financialRules.GetApplicableAsync(model.StationId, model.FuelTypeId);
        var charges = _financialRules.CalculateCharges(model.Quantity, unitPrice, model.DiscountAmount, chargeRule);
        if (model.DiscountAmount > charges.FuelSubtotal)
        {
            await saleDbTransaction.CommitAsync();
            ModelState.AddModelError(nameof(model.DiscountAmount), "Discount cannot exceed the fuel subtotal.");
            model.IsAllowed = true;
            model.VehicleId = eligibility.Vehicle.Id;
            await RepopulateDropdownsAsync(model);
            return View(model);
        }
        var servicePerLiter = charges.ServiceChargePerLiter;
        var serviceAmount = charges.ServiceChargeAmount;
        var taxPerLiter = charges.TaxPerLiter;
        var taxAmount = charges.TaxAmount;

        var transaction = new FuelTransaction
        {
            VehicleId = eligibility.Vehicle.Id,
            StationId = model.StationId,
            PumpId = model.PumpId,
            FuelTypeId = model.FuelTypeId,
            Quantity = model.Quantity,
            UnitPrice = unitPrice,
            ServiceChargePerLiter = servicePerLiter,
            ServiceChargeAmount = serviceAmount,
            TaxPerLiter = taxPerLiter,
            TaxAmount = taxAmount,
            AppliedStationFinancialRuleId = chargeRule.RuleId,
            ServiceChargeEnabledSnapshot = chargeRule.ServiceChargeEnabled,
            ConfiguredServiceChargePerLiterSnapshot = chargeRule.ConfiguredServiceChargePerLiter,
            TaxEnabledSnapshot = chargeRule.TaxEnabled,
            TaxCalculationModeSnapshot = chargeRule.TaxCalculationMode,
            TaxConfiguredValueSnapshot = chargeRule.TaxCalculationMode == TaxCalculationModes.Percentage ? chargeRule.TaxRatePercent : chargeRule.TaxPerLiter,
            TaxRatePercentSnapshot = chargeRule.TaxCalculationMode == TaxCalculationModes.Percentage ? chargeRule.TaxRatePercent : 0m,
            DiscountAmount = charges.DiscountAmount,
            PaymentMethodName = selectedPayment!.Name,
            PaymentMethodCategory = selectedPayment.Category,
            PaymentReference = string.IsNullOrWhiteSpace(model.PaymentReference) ? null : model.PaymentReference.Trim(),
            PaymentRemarks = string.IsNullOrWhiteSpace(model.PaymentRemarks) ? null : model.PaymentRemarks.Trim(),
            PaymentStatus = "Completed",
            OperatorUserId = userId,
            TransactionDate = DateTime.UtcNow,
            ReceiptNumber = $"RCPT-{DateTime.UtcNow:yyyyMMddHHmmss}",
            // Feature 1: tag the transaction to the override that authorized it, if any.
            OverrideRequestId = eligibility.AppliedOverrideRequestId
        };

        var categoryDurationHours = eligibility.Vehicle.VehicleCategoryId.HasValue
            ? await _db.VehicleCategories.Where(c => c.Id == eligibility.Vehicle.VehicleCategoryId.Value && c.IsActive).Select(c => (int?)c.RestrictionDurationHours).FirstOrDefaultAsync()
            : null;
        var appliedDurationHours = eligibility.Vehicle.CustomRestrictionDurationHours ?? categoryDurationHours ?? 72;
        var restrictionDuration = TimeSpan.FromHours(appliedDurationHours);
        transaction.AppliedRestrictionDurationHours = appliedDurationHours;
        transaction.RestrictionStartedAt = transaction.TransactionDate;
        transaction.RestrictionEndsAt = transaction.TransactionDate.Add(restrictionDuration);
        eligibility.Vehicle.LastRefuelingAt = transaction.TransactionDate;
        eligibility.Vehicle.RestrictionStartedAt = transaction.TransactionDate;
        eligibility.Vehicle.RestrictionEndsAt = transaction.RestrictionEndsAt;
        eligibility.Vehicle.IsRestricted = true;

        pump.Tank.CurrentLevel -= model.Quantity;

        _db.FuelTransactions.Add(transaction);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(userId, "VehicleRestriction.Start", $"Plate {eligibility.Vehicle.PlateNumber}; began {transaction.RestrictionStartedAt:O}; ends {transaction.RestrictionEndsAt:O}; duration {restrictionDuration.TotalHours} hours.");

        if (eligibility.AppliedOverrideRequestId.HasValue)
        {
            // Feature 1: the vehicle automatically is restricted again according to its category policy now.
            await _restriction.MarkOverrideConsumedAsync(eligibility.AppliedOverrideRequestId.Value);
        }

        await _audit.LogAsync(userId, "FuelTransaction.Create",
            $"Plate {eligibility.Vehicle.PlateNumber}, {model.Quantity} L @ {unitPrice:C}/L; fuel {charges.FuelSubtotal:C}; service {serviceAmount:C} ({servicePerLiter:C}/L; configured={chargeRule.ConfiguredServiceChargePerLiter:C}, enabled={chargeRule.ServiceChargeEnabled}); tax {taxAmount:C} (enabled={chargeRule.TaxEnabled}; mode={chargeRule.TaxCalculationMode}; rate={transaction.TaxConfiguredValueSnapshot}); discount {charges.DiscountAmount:C}; total {charges.TotalPayable:C}; payment {selectedPayment.Name} ({selectedPayment.Category}); status {transaction.PaymentStatus}; reference {transaction.PaymentReference ?? "none"}; receipt {transaction.ReceiptNumber}" +
            (eligibility.AppliedOverrideRequestId.HasValue ? $", via override #{eligibility.AppliedOverrideRequestId}" : ""));

        // Billing System: generate the invoice for this refill using the station's tax rate.
        await _db.Entry(transaction).Reference(t => t.FuelType).LoadAsync();
        var station = await _db.Stations.FindAsync(model.StationId);
        var invoice = await _billing.CreateInvoiceAsync(
            transaction, model.CustomerName, model.PaymentMethod, charges.DiscountAmount,
            0, userId);

        await saleDbTransaction.CommitAsync();
        TempData["Success"] = $"Sale recorded. Invoice #{invoice.InvoiceNumber}.";
        return RedirectToAction("Print", "Invoices", new { id = invoice.Id });
    }

    // POST: /FuelTransactions/RegisterVehicle
    // Feature 1: operator quick-registers an unknown vehicle directly from the Fuel Sale
    // search screen. Performs a duplicate-plate check before saving, then redirects back
    // to the Search screen with the plate pre-filled so the operator can proceed to fuel.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RegisterVehicle(
        string? PlateNumber, string? OwnerName, string? Organization, string? VehicleType,
        int FuelTypeId, decimal MaximumFuelLimit, string? FaydaNumber, string? ReturnPlate,
        int? VehicleCategoryId, int? CustomRestrictionDurationHours, string? Remarks)
    {
        _vehicleManagement.EnsureCanRegister(User);
        var normalizedPlate = (PlateNumber ?? ReturnPlate ?? string.Empty).Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(normalizedPlate) || normalizedPlate.Length > 20 || string.IsNullOrWhiteSpace(OwnerName) || OwnerName.Trim().Length > 150)
        {
            TempData["Error"] = "Plate number and vehicle owner/department are required; maximum lengths are 20 and 150 characters.";
            return RedirectToAction(nameof(Search), new { q = normalizedPlate });
        }
        if ((!string.IsNullOrWhiteSpace(Organization) && Organization.Trim().Length > 150)
            || (!string.IsNullOrWhiteSpace(VehicleType) && VehicleType.Trim().Length > 100)
            || (!string.IsNullOrWhiteSpace(FaydaNumber) && (FaydaNumber.Trim().Length < 8 || FaydaNumber.Trim().Length > 32 || !System.Text.RegularExpressions.Regex.IsMatch(FaydaNumber.Trim(), @"^[A-Za-z0-9-]+$"))))
        {
            TempData["Error"] = "Organization, vehicle type, or National ID does not meet validation requirements.";
            return RedirectToAction(nameof(Search), new { q = normalizedPlate });
        }
        var maximumFuelLimitHasBindingError = ModelState.TryGetValue(nameof(MaximumFuelLimit), out var maximumFuelLimitState)
            && maximumFuelLimitState.Errors.Count > 0;
        if (MaximumFuelLimit < 0.01m || MaximumFuelLimit > 9999999999999999.99m || maximumFuelLimitHasBindingError)
        {
            TempData["Error"] = Vehicle.MaximumFuelLimitValidationMessage;
            return RedirectToAction(nameof(Search), new { q = normalizedPlate });
        }
        if (!await _db.FuelTypes.AnyAsync(f => f.Id == FuelTypeId))
        {
            TempData["Error"] = "Choose a valid fuel type.";
            return RedirectToAction(nameof(Search), new { q = normalizedPlate });
        }
        if (await _db.Vehicles.AnyAsync(v => v.PlateNumber == normalizedPlate))
        {
            TempData["Error"] = $"Vehicle with plate '{normalizedPlate}' is already registered. Proceeding to eligibility check.";
            return RedirectToAction(nameof(Search), new { q = normalizedPlate });
        }
        var category = VehicleCategoryId.HasValue
            ? await _db.VehicleCategories.FirstOrDefaultAsync(c => c.Id == VehicleCategoryId.Value && c.IsActive)
            : null;
        if (category is null)
        {
            TempData["Error"] = "Select an active vehicle category.";
            return RedirectToAction(nameof(Search), new { q = normalizedPlate });
        }

        int? vehiclePlanOverride = null;
        if (User.IsInRole(Roles.SuperAdministrator) && CustomRestrictionDurationHours.HasValue)
        {
            if (!new[] { 24, 48, 72, 168, 336, 360 }.Contains(CustomRestrictionDurationHours.Value))
            {
                TempData["Error"] = "Choose a supported restriction plan (24, 48, 72, 168, 336, or 360 hours).";
                return RedirectToAction(nameof(Search), new { q = normalizedPlate });
            }
            if (CustomRestrictionDurationHours.Value != category.RestrictionDurationHours)
                vehiclePlanOverride = CustomRestrictionDurationHours.Value;
        }
        if (!string.IsNullOrWhiteSpace(Remarks) && Remarks.Trim().Length > 500)
        {
            TempData["Error"] = "Remarks must be 500 characters or fewer.";
            return RedirectToAction(nameof(Search), new { q = normalizedPlate });
        }

        var vehicle = new Vehicle
        {
            PlateNumber = normalizedPlate,
            OwnerName = OwnerName.Trim(),
            Organization = string.IsNullOrWhiteSpace(Organization) ? null : Organization.Trim(),
            VehicleType = string.IsNullOrWhiteSpace(VehicleType) ? null : VehicleType.Trim(),
            FuelTypeId = FuelTypeId,
            VehicleCategoryId = category.Id,
            CustomRestrictionDurationHours = vehiclePlanOverride,
            Remarks = string.IsNullOrWhiteSpace(Remarks) ? null : Remarks.Trim(),
            MaximumFuelLimit = MaximumFuelLimit,
            FaydaNumberProtected = string.IsNullOrWhiteSpace(FaydaNumber) ? null : _nationalIdProtector.Protect(FaydaNumber.Trim()),
            Status = VehicleStatus.Active,
            CreatedAt = DateTime.UtcNow
        };

        await _vehicleManagement.RegisterAsync(vehicle, User);

        var userId = _userManager.GetUserId(User)!;
        var effectiveHours = vehiclePlanOverride ?? category.RestrictionDurationHours;
        await _audit.LogAsync(userId, "Vehicle.RegisterFromPOS",
            $"Plate {vehicle.PlateNumber}; owner/department {vehicle.OwnerName}; category {category.Name} (#{category.Id}); effective plan {effectiveHours}h; per-vehicle override {(vehiclePlanOverride.HasValue ? "yes" : "no")}; remarks {vehicle.Remarks ?? "none"}; Fayda ID recorded: {!string.IsNullOrWhiteSpace(vehicle.FaydaNumberProtected)}.");

        TempData["Success"] = $"Vehicle {vehicle.PlateNumber} registered under {category.Name} ({effectiveHours} hours). Checking eligibility...";
        return RedirectToAction(nameof(Search), new { q = normalizedPlate });
    }

    // Legacy route — redirects to the invoice print view (invoices are now the
    // canonical billing document; kept so any old bookmarked receipt links still work).
    [HttpGet]
    public async Task<IActionResult> Receipt(int id)
    {
        var invoice = await _db.Invoices.FirstOrDefaultAsync(i => i.FuelTransactionId == id);
        if (invoice is null) return NotFound();

        return RedirectToAction("Print", "Invoices", new { id = invoice.Id });
    }

    // GET: /FuelTransactions/Index — transaction history with basic filtering.
    // Feature 5/6: Station Administrators/Operators only see their assigned station(s) history.
    [HttpGet]
    public async Task<IActionResult> Index(DateTime? from, DateTime? to, string? paymentMethod, string? paymentStatus, int? stationId)
    {
        var visibleStationIds = await _stationScope.GetVisibleStationIdsAsync(User);

        var query = _db.FuelTransactions
            .Include(t => t.Vehicle)
            .Include(t => t.Station)
            .Include(t => t.FuelType)
            .OrderByDescending(t => t.TransactionDate)
            .AsQueryable();

        if (visibleStationIds is not null) query = query.Where(t => visibleStationIds.Contains(t.StationId));
        if (from.HasValue) query = query.Where(t => t.TransactionDate >= from.Value);
        if (to.HasValue) query = query.Where(t => t.TransactionDate <= to.Value);
        if (!string.IsNullOrWhiteSpace(paymentMethod)) query = query.Where(t => t.PaymentMethodName == paymentMethod);
        if (!string.IsNullOrWhiteSpace(paymentStatus)) query = query.Where(t => t.PaymentStatus == paymentStatus);
        if (stationId.HasValue) query = query.Where(t => t.StationId == stationId.Value);
        ViewBag.PaymentMethods = await _db.ConfiguredPaymentMethods.AsNoTracking().OrderBy(p => p.Name).Select(p => p.Name).Distinct().ToListAsync();
        var reportStations = _db.Stations.AsNoTracking().AsQueryable(); if (visibleStationIds is not null) reportStations = reportStations.Where(s => visibleStationIds.Contains(s.Id));
        ViewBag.ReportStations = await reportStations.OrderBy(s => s.Name).Select(s => new StationOption(s.Id, s.Name)).ToListAsync();
        ViewBag.SelectedPaymentMethod = paymentMethod; ViewBag.PaymentStatus = paymentStatus; ViewBag.StationId = stationId;
        return View(await query.Take(200).ToListAsync());
    }
}
