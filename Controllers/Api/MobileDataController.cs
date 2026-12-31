using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Security.Claims;
using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services;
using GasStationSystem.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GasStationSystem.Controllers.Api;

public sealed class MobileFuelDispenseRequest
{
    [Required, StringLength(20)] public string PlateNumber { get; set; } = string.Empty;
    [Range(1, int.MaxValue)] public int DispenserId { get; set; }
    [Range(1, int.MaxValue)] public int FuelTypeId { get; set; }
    [Range(typeof(decimal), "0.01", "999999.99")] public decimal Quantity { get; set; }
    [Range(1, int.MaxValue)] public int ConfiguredPaymentMethodId { get; set; }
    [Range(typeof(decimal), "0", "9999999999999999.99")] public decimal DiscountAmount { get; set; }
    [StringLength(150)] public string? PaymentReference { get; set; }
    [StringLength(500)] public string? PaymentRemarks { get; set; }
    [StringLength(150)] public string? CustomerName { get; set; }
    /// <summary>Client-generated idempotency key; a retried sale returns the original receipt.</summary>
    [Required, StringLength(64, MinimumLength = 8)] public string ClientRequestId { get; set; } = string.Empty;
}

/// <summary>
/// Fuel dispensing, transaction history, and invoices for the mobile app.
/// All financial calculations come from the shared pricing/restriction/billing services.
/// </summary>
[Route("api/mobile")]
public sealed class MobileDataController : MobileApiBaseController
{
    private const int MaxClientRequestIdLength = 64;
    private readonly IRefillRestrictionService _restriction;
    private readonly IStationPriceService _prices;
    private readonly IStationFinancialRuleService _financialRules;
    private readonly IRefillThresholdService _thresholds;
    private readonly IBillingService _billing;
    private readonly INotificationService _notifications;
    private readonly IInvoiceDocumentService _documents;

    public MobileDataController(ApplicationDbContext db, IStationScopeService stationScope, IAuditService audit,
        UserManager<ApplicationUser> users, IRefillRestrictionService restriction, IStationPriceService prices,
        IStationFinancialRuleService financialRules, IRefillThresholdService thresholds, IBillingService billing,
        INotificationService notifications, IInvoiceDocumentService documents) : base(db, stationScope, audit, users)
    {
        _restriction = restriction; _prices = prices; _financialRules = financialRules;
        _thresholds = thresholds; _billing = billing; _notifications = notifications; _documents = documents;
    }

    [Authorize(Policy = "MobilePermission:" + MobilePermissionKeys.FuelDispense), HttpPost("fuel/dispense")]
    public async Task<IActionResult> DispenseFuel([FromBody] MobileFuelDispenseRequest request)
    {
        var clientRequestId = request.ClientRequestId?.Trim();
        if (string.IsNullOrWhiteSpace(clientRequestId) || clientRequestId.Length > MaxClientRequestIdLength)
            return BadRequestError("A client request id is required so the sale cannot be duplicated.");

        var existing = await Db.FuelTransactions.AsNoTracking().FirstOrDefaultAsync(t => t.ClientRequestId == clientRequestId);
        if (existing is not null)
        {
            if (!await CanAccessStationAsync(existing.StationId)) return Forbidden();
            return Ok(await DispensePayloadAsync(existing.Id, duplicate: true));
        }

        var normalizedPlate = request.PlateNumber.Trim().ToUpperInvariant();
        var dispenser = await Db.Pumps.Include(p => p.Tank).Include(p => p.Station)
            .FirstOrDefaultAsync(p => p.Id == request.DispenserId && p.IsOperational);
        if (dispenser?.Tank is null) return BadRequestError("Select an operational dispenser with a configured tank.");
        if (!await CanAccessStationAsync(dispenser.StationId)) return Forbidden();
        if (dispenser.Tank.FuelTypeId != request.FuelTypeId)
            return BadRequestError("The selected dispenser does not serve the requested fuel type.");
        var stationId = dispenser.StationId;

        await using var saleTransaction = await Db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        var vehicleId = await Db.Vehicles.Where(v => v.PlateNumber.ToUpper() == normalizedPlate).Select(v => (int?)v.Id).SingleOrDefaultAsync();
        if (!vehicleId.HasValue) return NotFound(new { error = "Vehicle not found." });
        var connection = Db.Database.GetDbConnection();
        await using (var lockCommand = connection.CreateCommand())
        {
            lockCommand.Transaction = saleTransaction.GetDbTransaction();
            lockCommand.CommandText = "SELECT pg_advisory_xact_lock(73120, @vehicleId)";
            var parameter = lockCommand.CreateParameter();
            parameter.ParameterName = "vehicleId";
            parameter.Value = vehicleId.Value;
            lockCommand.Parameters.Add(parameter);
            await lockCommand.ExecuteScalarAsync();
        }

        var eligibility = await _restriction.CheckEligibilityAsync(normalizedPlate, CurrentUserId);
        if (!eligibility.IsAllowed || eligibility.Vehicle is null)
            return Conflict(new { error = eligibility.Message });
        if (eligibility.Vehicle.FuelTypeId != request.FuelTypeId)
            return BadRequestError("The selected fuel type does not match the registered vehicle.");

        var paymentMethod = await Db.ConfiguredPaymentMethods.SingleOrDefaultAsync(p => p.Id == request.ConfiguredPaymentMethodId && p.IsActive);
        if (paymentMethod is null) return BadRequestError("Select an active payment method.");
        if (!paymentMethod.RequiresReference)
        {
            // No reference needed for cash-like methods.
        }
        else if (string.IsNullOrWhiteSpace(request.PaymentReference))
            return BadRequestError("A payment reference is required for this payment method.");
        if (request.Quantity > eligibility.Vehicle.MaximumFuelLimit)
            return BadRequestError("Requested quantity exceeds the vehicle's maximum fuel limit.");
        if (request.Quantity > dispenser.Tank.CurrentLevel)
            return Conflict(new { error = "The selected tank does not have enough fuel." });

        var price = await _prices.GetCurrentPriceAsync(stationId, request.FuelTypeId);
        if (request.DiscountAmount > request.Quantity * price) return BadRequestError("Discount cannot exceed the fuel subtotal.");
        var threshold = await _thresholds.EvaluateAsync(eligibility.Vehicle, dispenser.Tank, request.Quantity);
        if (!threshold.IsAllowed) return Conflict(new { error = threshold.WarningMessage ?? "The refill exceeds a configured threshold." });
        var rule = await _financialRules.GetApplicableAsync(stationId, request.FuelTypeId);
        var charges = _financialRules.CalculateCharges(request.Quantity, price, request.DiscountAmount, rule);

        var transaction = new FuelTransaction
        {
            VehicleId = eligibility.Vehicle.Id, StationId = stationId, PumpId = dispenser.Id, FuelTypeId = request.FuelTypeId,
            Quantity = request.Quantity, UnitPrice = price, ServiceChargePerLiter = charges.ServiceChargePerLiter,
            ServiceChargeAmount = charges.ServiceChargeAmount, TaxPerLiter = charges.TaxPerLiter, TaxAmount = charges.TaxAmount,
            AppliedStationFinancialRuleId = rule.RuleId,
            ServiceChargeEnabledSnapshot = rule.ServiceChargeEnabled, ConfiguredServiceChargePerLiterSnapshot = rule.ConfiguredServiceChargePerLiter,
            TaxEnabledSnapshot = rule.TaxEnabled, TaxCalculationModeSnapshot = rule.TaxCalculationMode,
            TaxConfiguredValueSnapshot = rule.TaxCalculationMode == TaxCalculationModes.Percentage ? rule.TaxRatePercent : rule.TaxPerLiter,
            TaxRatePercentSnapshot = rule.TaxCalculationMode == TaxCalculationModes.Percentage ? rule.TaxRatePercent : 0m,
            DiscountAmount = charges.DiscountAmount, PaymentMethodName = paymentMethod.Name, PaymentMethodCategory = paymentMethod.Category,
            PaymentReference = string.IsNullOrWhiteSpace(request.PaymentReference) ? null : request.PaymentReference.Trim(),
            PaymentRemarks = string.IsNullOrWhiteSpace(request.PaymentRemarks) ? null : request.PaymentRemarks.Trim(),
            PaymentStatus = "Completed", OperatorUserId = CurrentUserId, TransactionDate = DateTime.UtcNow,
            ReceiptNumber = $"RCPT-{DateTime.UtcNow:yyyyMMddHHmmss}", OverrideRequestId = eligibility.AppliedOverrideRequestId,
            ClientRequestId = clientRequestId
        };
        var categoryHours = eligibility.Vehicle.VehicleCategoryId.HasValue
            ? await Db.VehicleCategories.Where(c => c.Id == eligibility.Vehicle.VehicleCategoryId.Value && c.IsActive)
                .Select(c => (int?)c.RestrictionDurationHours).SingleOrDefaultAsync()
            : null;
        var durationHours = eligibility.Vehicle.CustomRestrictionDurationHours ?? categoryHours ?? 72;
        transaction.AppliedRestrictionDurationHours = durationHours;
        transaction.RestrictionStartedAt = transaction.TransactionDate;
        transaction.RestrictionEndsAt = transaction.TransactionDate.AddHours(durationHours);
        eligibility.Vehicle.LastRefuelingAt = transaction.TransactionDate;
        eligibility.Vehicle.RestrictionStartedAt = transaction.TransactionDate;
        eligibility.Vehicle.RestrictionEndsAt = transaction.RestrictionEndsAt;
        eligibility.Vehicle.IsRestricted = true;
        var tank = dispenser.Tank;
        tank.CurrentLevel -= request.Quantity;
        Db.FuelTransactions.Add(transaction);
        try
        {
            await Db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            // A concurrent retry of the same client request won; return its result instead of duplicating the sale.
            await saleTransaction.RollbackAsync();
            Db.ChangeTracker.Clear();
            var winner = await Db.FuelTransactions.AsNoTracking().FirstOrDefaultAsync(t => t.ClientRequestId == clientRequestId);
            if (winner is null) return ConflictError("This sale was already recorded.");
            return Ok(await DispensePayloadAsync(winner.Id, duplicate: true));
        }

        if (eligibility.AppliedOverrideRequestId.HasValue) await _restriction.MarkOverrideConsumedAsync(eligibility.AppliedOverrideRequestId.Value);
        await Db.Entry(transaction).Reference(t => t.FuelType).LoadAsync();
        var invoicePaymentMethod = Enum.TryParse<PaymentMethod>(paymentMethod.Category, ignoreCase: true, out var parsedPaymentMethod)
            ? parsedPaymentMethod : PaymentMethod.Cash;
        var invoice = await _billing.CreateInvoiceAsync(transaction, request.CustomerName, invoicePaymentMethod, charges.DiscountAmount, 0, CurrentUserId);
        await Audit.LogAsync(CurrentUserId, "FuelTransaction.Create",
            $"Plate {eligibility.Vehicle.PlateNumber}, {request.Quantity}L at station #{stationId}; total={charges.TotalPayable}; invoice={invoice.InvoiceNumber}; receipt={transaction.ReceiptNumber}; clientRequestId={clientRequestId} (mobile).",
            HttpContext.Connection.RemoteIpAddress?.ToString());
        await saleTransaction.CommitAsync();

        if (tank.CurrentLevel <= tank.LowStockThreshold)
            await _notifications.SendAsync(NotificationType.LowFuelWarning,
                $"Tank {tank.TankCode} at {dispenser.Station?.Name} is low: {tank.CurrentLevel:0.##} L remaining (threshold {tank.LowStockThreshold:0.##} L).",
                targetRoles: new[] { Roles.SuperAdministrator, Roles.StationManager, Roles.Operator });

        return Ok(await DispensePayloadAsync(transaction.Id, duplicate: false));
    }

    [Authorize(Policy = "MobilePermission:" + MobilePermissionKeys.TransactionsView), HttpGet("transactions")]
    public async Task<IActionResult> Transactions([FromQuery] int? take, [FromQuery] int? stationId, [FromQuery] int? fuelTypeId,
        [FromQuery] int? vehicleId, [FromQuery] string? plate, [FromQuery] DateTime? fromUtc, [FromQuery] DateTime? toUtc,
        [FromQuery] string? paymentStatus)
    {
        var visible = await VisibleStationIdsAsync();
        if (stationId is > 0 && !await CanAccessStationAsync(stationId.Value)) return Forbidden();
        if (stationId is not > 0 && visible is { Count: 1 }) stationId = visible[0];

        var query = Db.FuelTransactions.AsNoTracking()
            .Include(t => t.Vehicle).Include(t => t.Station).Include(t => t.Pump).Include(t => t.FuelType)
            .AsQueryable();
        if (visible is not null) query = query.Where(t => visible.Contains(t.StationId));
        if (stationId is > 0) query = query.Where(t => t.StationId == stationId.Value);
        if (fuelTypeId is > 0) query = query.Where(t => t.FuelTypeId == fuelTypeId.Value);
        if (vehicleId is > 0) query = query.Where(t => t.VehicleId == vehicleId.Value);
        if (!string.IsNullOrWhiteSpace(plate))
        {
            var term = plate.Trim().ToUpperInvariant();
            query = query.Where(t => t.Vehicle!.PlateNumber.ToUpper().Contains(term));
        }
        if (fromUtc.HasValue) query = query.Where(t => t.TransactionDate >= fromUtc.Value);
        if (toUtc.HasValue) query = query.Where(t => t.TransactionDate <= toUtc.Value);
        if (!string.IsNullOrWhiteSpace(paymentStatus)) query = query.Where(t => t.PaymentStatus == paymentStatus);

        var rows = await query.OrderByDescending(t => t.TransactionDate).Take(PageSize(take, 50, 300)).ToListAsync();
        var invoiceMap = await Db.Invoices.AsNoTracking().Where(i => rows.Select(r => r.Id).Contains(i.FuelTransactionId))
            .Select(i => new { i.FuelTransactionId, i.Id, i.InvoiceNumber }).ToDictionaryAsync(i => i.FuelTransactionId, i => new { i.Id, i.InvoiceNumber });
        var userIds = rows.Select(t => t.OperatorUserId).Distinct().ToList();
        var names = await Db.Users.Where(u => userIds.Contains(u.Id)).Select(u => new { u.Id, u.FullName }).ToDictionaryAsync(u => u.Id, u => u.FullName);

        return Ok(new
        {
            stationId,
            transactions = rows.Select(t => new
            {
                t.Id, t.ReceiptNumber, t.TransactionDate, t.Quantity, t.UnitPrice,
                fuelSubtotal = Math.Max(0m, t.Quantity * t.UnitPrice - t.DiscountAmount), t.DiscountAmount,
                t.ServiceChargePerLiter, t.ServiceChargeAmount, t.TaxPerLiter, t.TaxAmount, total = t.Total,
                t.PaymentMethodName, t.PaymentMethodCategory, t.PaymentStatus, t.PaymentReference,
                vehicleId = t.VehicleId, vehiclePlate = t.Vehicle?.PlateNumber, ownerName = t.Vehicle?.OwnerName,
                stationName = t.Station?.Name, dispenserCode = t.Pump?.PumpCode, fuelType = t.FuelType?.Name,
                operatorName = names.TryGetValue(t.OperatorUserId, out var n) ? n : t.OperatorUserId,
                t.RestrictionEndsAt, t.OverrideRequestId, t.ClientRequestId,
                invoiceId = invoiceMap.TryGetValue(t.Id, out var inv) ? inv.Id : (int?)null,
                invoiceNumber = invoiceMap.TryGetValue(t.Id, out var inv2) ? inv2.InvoiceNumber : null
            })
        });
    }

    [Authorize(Policy = "MobilePermission:" + MobilePermissionKeys.InvoicesManage), HttpGet("invoices")]
    public async Task<IActionResult> Invoices([FromQuery] int? take, [FromQuery] int? stationId, [FromQuery] DateTime? fromUtc,
        [FromQuery] DateTime? toUtc, [FromQuery] string? paymentStatus, [FromQuery] string? plate)
    {
        var visible = await VisibleStationIdsAsync();
        if (stationId is > 0 && !await CanAccessStationAsync(stationId.Value)) return Forbidden();

        var query = Db.Invoices.AsNoTracking().Include(i => i.FuelTransaction).ThenInclude(t => t!.Vehicle)
            .Include(i => i.FuelTransaction).ThenInclude(t => t!.Station).AsQueryable();
        if (visible is not null) query = query.Where(i => i.FuelTransaction != null && visible.Contains(i.FuelTransaction.StationId));
        if (stationId is > 0) query = query.Where(i => i.FuelTransaction!.StationId == stationId.Value);
        if (fromUtc.HasValue) query = query.Where(i => i.CreatedAt >= fromUtc.Value);
        if (toUtc.HasValue) query = query.Where(i => i.CreatedAt <= toUtc.Value);
        if (!string.IsNullOrWhiteSpace(paymentStatus)) query = query.Where(i => i.PaymentStatusSnapshot == paymentStatus);
        if (!string.IsNullOrWhiteSpace(plate))
        {
            var term = plate.Trim().ToUpperInvariant();
            query = query.Where(i => i.FuelTransaction!.Vehicle!.PlateNumber.ToUpper().Contains(term));
        }

        var rows = await query.OrderByDescending(i => i.CreatedAt).Take(PageSize(take, 50, 300))
            .Select(i => new
            {
                i.Id, i.InvoiceNumber, i.CreatedAt, i.GrandTotal,
                PaymentStatus = i.PaymentStatusSnapshot, PaymentMethod = i.PaymentMethodNameSnapshot,
                ReceiptNumber = i.FuelTransaction!.ReceiptNumber, VehiclePlate = i.FuelTransaction.Vehicle!.PlateNumber,
                StationId = i.FuelTransaction.StationId, StationName = i.FuelTransaction.Station!.Name,
                ServiceCharge = i.ServiceChargeAmount, Tax = i.TaxAmount
            }).ToListAsync();
        return Ok(new { stationId, invoices = rows });
    }

    [Authorize(Policy = "MobilePermission:" + MobilePermissionKeys.InvoicesManage), HttpGet("invoices/{id:int}")]
    public async Task<IActionResult> Invoice(int id)
    {
        var invoice = await Db.Invoices.AsNoTracking()
            .Include(i => i.FuelTransaction).ThenInclude(t => t!.Vehicle)
            .Include(i => i.FuelTransaction).ThenInclude(t => t!.Station)
            .Include(i => i.FuelTransaction).ThenInclude(t => t!.Pump)
            .Include(i => i.FuelTransaction).ThenInclude(t => t!.FuelType)
            .FirstOrDefaultAsync(i => i.Id == id);
        if (invoice?.FuelTransaction is null) return NotFound();
        if (!await CanAccessStationAsync(invoice.FuelTransaction.StationId)) return Forbidden();
        var t = invoice.FuelTransaction;
        var paidBy = await Db.Users.Where(u => u.Id == t.OperatorUserId).Select(u => u.FullName).FirstOrDefaultAsync();
        return Ok(new
        {
            invoice.Id, invoice.InvoiceNumber, invoice.CreatedAt, invoice.CustomerName,
            invoice.Subtotal, invoice.DiscountAmount, invoice.TaxAmount, invoice.TaxCalculationModeSnapshot,
            invoice.TaxConfiguredValueSnapshot, invoice.TaxRatePercentSnapshot,
            invoice.ServiceChargeAmount, invoice.ServiceChargePerLiterSnapshot, invoice.GrandTotal,
            PaymentStatus = invoice.PaymentStatusSnapshot, PaymentMethod = invoice.PaymentMethodNameSnapshot,
            invoice.PaymentReferenceSnapshot, invoice.StationNameSnapshot,
            stationId = t.StationId, stationName = t.Station?.Name,
            dispenserId = t.PumpId, dispenserCode = t.Pump?.PumpCode,
            fuelType = t.FuelType?.Name, vehicleId = t.VehicleId, vehiclePlate = t.Vehicle?.PlateNumber, ownerName = t.Vehicle?.OwnerName,
            quantity = t.Quantity, unitPrice = t.UnitPrice, receiptNumber = t.ReceiptNumber,
            transactionDate = t.TransactionDate, operatorName = paidBy, transactionId = t.Id
        });
    }

    [Authorize(Policy = "MobilePermission:" + MobilePermissionKeys.InvoicesManage), HttpGet("invoices/{id:int}/pdf")]
    public async Task<IActionResult> InvoicePdf(int id, [FromQuery] string paperSize = "A4")
    {
        var stationId = await Db.Invoices.AsNoTracking().Where(i => i.Id == id && i.FuelTransaction != null)
            .Select(i => (int?)i.FuelTransaction!.StationId).FirstOrDefaultAsync();
        if (!stationId.HasValue) return NotFound();
        if (!await CanAccessStationAsync(stationId.Value)) return Forbidden();
        var normalized = OverridePdfBuilder.NormalizePaperSize(paperSize);
        var bytes = await _documents.GeneratePdfAsync(id, normalized);
        if (bytes is null) return NotFound();
        var number = await Db.Invoices.AsNoTracking().Where(i => i.Id == id).Select(i => i.InvoiceNumber).FirstOrDefaultAsync() ?? $"INV-{id}";
        await WriteAuditAsync("Invoice.PdfExport", $"Invoice {number}; paper {normalized}; mobile download.");
        return File(bytes, "application/pdf", $"{number}-{normalized}.pdf");
    }

    private async Task<object> DispensePayloadAsync(int transactionId, bool duplicate)
    {
        var t = await Db.FuelTransactions.AsNoTracking()
            .Include(x => x.Vehicle).Include(x => x.Station).Include(x => x.Pump).Include(x => x.FuelType)
            .FirstOrDefaultAsync(x => x.Id == transactionId) ?? throw new InvalidOperationException("Transaction not found.");
        var invoice = await Db.Invoices.AsNoTracking().FirstOrDefaultAsync(i => i.FuelTransactionId == transactionId);
        var operatorName = await Db.Users.Where(u => u.Id == t.OperatorUserId).Select(u => u.FullName).FirstOrDefaultAsync();
        return new
        {
            duplicate,
            transactionId = t.Id,
            clientRequestId = t.ClientRequestId,
            invoiceId = invoice?.Id,
            invoiceNumber = invoice?.InvoiceNumber,
            receiptNumber = t.ReceiptNumber,
            customerName = invoice?.CustomerName,
            stationId = t.StationId,
            stationName = t.Station?.Name,
            dispenserId = t.PumpId,
            dispenserCode = t.Pump?.PumpCode,
            fuelTypeId = t.FuelTypeId,
            fuelType = t.FuelType?.Name,
            vehicleId = t.VehicleId,
            vehiclePlate = t.Vehicle?.PlateNumber,
            ownerName = t.Vehicle?.OwnerName,
            operatorName,
            quantity = t.Quantity,
            unitPrice = t.UnitPrice,
            fuelSubtotal = Math.Max(0m, t.Quantity * t.UnitPrice - t.DiscountAmount),
            discount = t.DiscountAmount,
            serviceChargePerLiter = t.ServiceChargePerLiter,
            serviceCharge = t.ServiceChargeAmount,
            taxPerLiter = t.TaxPerLiter,
            tax = t.TaxAmount,
            total = t.Total,
            payment = new
            {
                method = t.PaymentMethodName,
                category = t.PaymentMethodCategory,
                reference = t.PaymentReference,
                remarks = t.PaymentRemarks,
                status = t.PaymentStatus,
                timeUtc = t.TransactionDate
            },
            restriction = new
            {
                hours = t.AppliedRestrictionDurationHours,
                startedAtUtc = t.RestrictionStartedAt,
                endsAtUtc = t.RestrictionEndsAt,
                overrideRequestId = t.OverrideRequestId
            }
        };
    }
}
