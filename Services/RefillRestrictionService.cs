using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;

namespace GasStationSystem.Services;

public class RefillRestrictionService : IRefillRestrictionService
{
    private readonly ApplicationDbContext _db;
    private readonly IAuditService _audit;
    private readonly INotificationService _notifications;
    private readonly UserManager<ApplicationUser> _users;

    public RefillRestrictionService(ApplicationDbContext db, IAuditService audit, INotificationService notifications, UserManager<ApplicationUser> users)
    {
        _db = db; _audit = audit; _notifications = notifications; _users = users;
    }

    public async Task<RefillEligibilityResult> CheckEligibilityAsync(string plateNumber, string? operatorUserId = null)
    {
        var normalizedPlate = plateNumber.Trim().ToUpperInvariant();

        var vehicle = await _db.Vehicles
            .Include(v => v.FuelType)
            .Include(v => v.VehicleCategory)
            .FirstOrDefaultAsync(v => v.PlateNumber.ToUpper() == normalizedPlate);

        if (vehicle is null)
        {
            return new RefillEligibilityResult
            {
                IsAllowed = false,
                Message = $"No vehicle found with plate number '{plateNumber}'. Register the vehicle first."
            };
        }

        if (vehicle.Status != VehicleStatus.Active)
        {
            return new RefillEligibilityResult
            {
                IsAllowed = false,
                Vehicle = vehicle,
                Message = $"Vehicle {vehicle.PlateNumber} is {vehicle.Status} and cannot be refueled."
            };
        }

        // Retrieve the vehicle's most recent fuel transaction, across ALL stations,
        // since the vehicle registry (and this restriction) is centralized (Module 4/5).
        var lastTransaction = await _db.FuelTransactions
            .Where(t => t.VehicleId == vehicle.Id)
            .OrderByDescending(t => t.TransactionDate)
            .FirstOrDefaultAsync();

        if (lastTransaction is null)
        {
            // No prior refill on record — nothing to restrict against.
            return new RefillEligibilityResult
            {
                IsAllowed = true,
                Vehicle = vehicle,
                Message = "No previous refill on record. Refill is allowed."
            };
        }

        var now = DateTime.UtcNow;
        // Restriction end is immutable for a completed refill. Later edits to a category
        // affect only new fuel transactions; legacy rows with no snapshot are backfilled once.
        var restrictionEnd = lastTransaction.RestrictionEndsAt ?? vehicle.RestrictionEndsAt
            ?? lastTransaction.TransactionDate.AddHours(vehicle.VehicleCategory?.RestrictionDurationHours ?? 72);
        if (!lastTransaction.RestrictionEndsAt.HasValue || vehicle.RestrictionEndsAt != restrictionEnd || vehicle.LastRefuelingAt != lastTransaction.TransactionDate)
        {
            if (!lastTransaction.RestrictionEndsAt.HasValue) lastTransaction.RestrictionEndsAt = restrictionEnd;
            if (!lastTransaction.RestrictionStartedAt.HasValue) lastTransaction.RestrictionStartedAt = lastTransaction.TransactionDate;
            vehicle.LastRefuelingAt = lastTransaction.TransactionDate;
            vehicle.RestrictionStartedAt = lastTransaction.RestrictionStartedAt;
            vehicle.RestrictionEndsAt = restrictionEnd;
            vehicle.IsRestricted = now < restrictionEnd;
            await _db.SaveChangesAsync();
        }
        var elapsed = now - lastTransaction.TransactionDate;

        if (now >= restrictionEnd)
        {
            if (vehicle.IsRestricted)
            {
                vehicle.IsRestricted = false;
                await _db.SaveChangesAsync();
                await _audit.LogAsync(operatorUserId ?? "system", "VehicleRestriction.Release", $"Vehicle {vehicle.PlateNumber} restriction expired at {restrictionEnd:O}.");
            }
            return new RefillEligibilityResult
            {
                IsAllowed = true,
                Vehicle = vehicle,
                LastTransaction = lastTransaction,
                Message = "Vehicle restriction period has expired. Refill is allowed."
            };
        }

        // Feature 1: an approved, not-yet-used override lifts the restriction for this
        // one specific refill only. Once consumed (see MarkOverrideConsumedAsync), the
        // vehicle is restricted again using its assigned category policy.
        var activeOverride = await _db.OverrideRequests
            .Where(r => r.VehicleId == vehicle.Id && r.Status == OverrideStatus.Approved && r.ConsumedAt == null)
            .OrderByDescending(r => r.ReviewedAt)
            .FirstOrDefaultAsync();

        if (activeOverride is not null)
        {
            return new RefillEligibilityResult
            {
                IsAllowed = true,
                Vehicle = vehicle,
                LastTransaction = lastTransaction,
                AppliedOverrideRequestId = activeOverride.Id,
                Message = $"Refill allowed under approved override #{activeOverride.Id}. " +
                          "The next restriction will use the vehicle category configured duration."
            };
        }

        var remaining = restrictionEnd - now;

        // Feature 4: log this block so it shows up in refill reports even if the
        // operator never files an override request for it.
        _db.BlockedRefillAttempts.Add(new BlockedRefillAttempt
        {
            VehicleId = vehicle.Id,
            LastRefillDate = lastTransaction.TransactionDate,
            RemainingRestriction = remaining,
            AttemptedByUserId = operatorUserId,
            AttemptedAt = DateTime.UtcNow
        });
        await _db.SaveChangesAsync();

        return new RefillEligibilityResult
        {
            IsAllowed = false,
            Vehicle = vehicle,
            LastTransaction = lastTransaction,
            TimeRemaining = remaining,
            Message = $"Vehicle {vehicle.PlateNumber} last refueled on " +
                      $"{lastTransaction.TransactionDate:yyyy-MM-dd HH:mm} UTC. " +
                      $"{remaining.Hours}h {remaining.Minutes}m remain before the next refill is allowed. " +
                      "An authorized user may request an early override below."
        };
    }

    private const string StationStampMissingMessage =
        "No active override-request stamp is configured for this station, so the request cannot be submitted yet. " +
        "Ask the Super Admin to configure the station stamp under Station Stamp Management, or save this request as a draft.";

    public async Task<OverrideRequest?> FindBySubmissionTokenAsync(Guid submissionToken, string requesterUserId)
    {
        if (submissionToken == Guid.Empty) return null;
        return await _db.OverrideRequests.AsNoTracking()
            .FirstOrDefaultAsync(r => r.SubmissionToken == submissionToken && r.RequestedByUserId == requesterUserId);
    }

    public async Task PreflightSubmitAsync(int vehicleId, int stationId, string requesterUserId, bool requireStationStamp = true)
    {
        await GetAuthorizedRestrictedVehicleAsync(vehicleId, stationId, requesterUserId);
        if (!requireStationStamp) return;
        var hasStationStamp = await _db.DocumentStamps.AnyAsync(s => s.StationId == stationId && !s.IsTradeOfficeStamp && s.IsActive && s.IncludeOnOverrideRequests);
        if (!hasStationStamp) throw new InvalidOperationException(StationStampMissingMessage);
    }

    public async Task<OverrideRequest> CreateDraftAsync(int vehicleId, int stationId, string requesterUserId, string reason, string detailedJustification, decimal requestedQuantity, Guid? submissionToken = null)
    {
        ValidateRequestText(reason, detailedJustification, requestedQuantity);
        var context = await GetAuthorizedRestrictedVehicleAsync(vehicleId, stationId, requesterUserId);
        var stationStamp = await _db.DocumentStamps.FirstOrDefaultAsync(s => s.StationId == stationId && !s.IsTradeOfficeStamp && s.IsActive && s.IncludeOnOverrideRequests);
        var stationLayouts = stationStamp is null ? new List<StampDocumentLayout>() : await _db.StampDocumentLayouts.Where(l => l.DocumentStampId == stationStamp.Id && l.DocumentType == "OverrideRequest").ToListAsync();

        // The row is inserted with a temporary reference, then given its permanent REQ-<id> reference. Both saves
        // (and the audit entry) are committed together, so a failure can never leave a "TMP-…" request behind.
        // When the caller already opened a transaction (the controller does) this joins it instead of nesting.
        async Task<OverrideRequest> WorkAsync()
        {
            var request = new OverrideRequest
            {
                RequestReferenceNumber = $"TMP-{Guid.NewGuid():N}",
                SubmissionToken = submissionToken == Guid.Empty ? null : submissionToken,
                VehicleId = vehicleId,
                RequestStationId = stationId,
                RequestedByUserId = requesterUserId,
                RegistrationNumberSnapshot = context.Vehicle.PlateNumber,
                Reason = reason.Trim(),
                DetailedJustification = detailedJustification.Trim(),
                RequestedQuantity = requestedQuantity,
                LastRefillDate = context.LastTransaction.TransactionDate,
                Status = OverrideStatus.Draft,
                RequestedAt = DateTime.UtcNow,
                RequestedReleaseAt = DateTime.UtcNow,
                RestrictionStartedAt = context.LastTransaction.RestrictionStartedAt ?? context.Vehicle.RestrictionStartedAt ?? context.LastTransaction.TransactionDate,
                RestrictionEndsAt = context.RestrictionEnd,
                RequestStationStampUrlSnapshot = stationStamp?.ImageUrl,
                RequestStationStampWidthPxSnapshot = stationStamp?.WidthPx,
                RequestStationStampLeftPercentSnapshot = stationStamp?.LeftPercent,
                RequestStationStampTopPercentSnapshot = stationStamp?.TopPercent,
                RequestStationStampLayoutSnapshot = stationStamp is null ? null : JsonSerializer.Serialize(stationLayouts)
            };
            _db.OverrideRequests.Add(request);
            await _db.SaveChangesAsync();
            request.RequestReferenceNumber = $"REQ-{request.Id:D8}";
            await _db.SaveChangesAsync();
            await _audit.LogAsync(requesterUserId, "OverrideRequest.CreateDraft", $"{request.RequestReferenceNumber}; vehicle {context.Vehicle.PlateNumber}; station #{stationId}.");
            return request;
        }

        if (_db.Database.CurrentTransaction is not null) return await WorkAsync();
        var strategy = _db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await _db.Database.BeginTransactionAsync();
            var created = await WorkAsync();
            await tx.CommitAsync();
            return created;
        });
    }

    public async Task<OverrideRequest> UpdateDraftAsync(int requestId, int stationId, string requesterUserId, string reason, string detailedJustification, decimal requestedQuantity)
    {
        ValidateRequestText(reason, detailedJustification, requestedQuantity);
        var requester = await GetTradeOfficeRequesterAsync(requesterUserId);
        var request = await _db.OverrideRequests.Include(r => r.Vehicle).FirstOrDefaultAsync(r => r.Id == requestId)
            ?? throw new InvalidOperationException("Override request not found.");
        if (request.RequestedByUserId != requester.Id || request.Status != OverrideStatus.Draft)
            throw new UnauthorizedAccessException("Only the owner may edit an override request while it is a draft.");
        var context = await GetAuthorizedRestrictedVehicleAsync(request.VehicleId, stationId, requesterUserId);
        request.RequestStationId = stationId;
        request.RegistrationNumberSnapshot = context.Vehicle.PlateNumber;
        request.Reason = reason.Trim();
        request.DetailedJustification = detailedJustification.Trim();
        request.RequestedQuantity = requestedQuantity;
        request.LastRefillDate = context.LastTransaction.TransactionDate;
        request.RestrictionStartedAt = context.LastTransaction.RestrictionStartedAt ?? context.Vehicle.RestrictionStartedAt ?? context.LastTransaction.TransactionDate;
        request.RestrictionEndsAt = context.RestrictionEnd;
        await _db.SaveChangesAsync();
        await _audit.LogAsync(requesterUserId, "OverrideRequest.ModifyDraft", $"{request.RequestReferenceNumber}; updated reason, justification, station #{stationId}, and requested quantity.");
        return request;
    }

    public async Task<OverrideRequest> SubmitDraftAsync(int requestId, string requesterUserId)
    {
        var requester = await GetTradeOfficeRequesterAsync(requesterUserId);
        var request = await _db.OverrideRequests.Include(r => r.Vehicle).FirstOrDefaultAsync(r => r.Id == requestId)
            ?? throw new InvalidOperationException("Override request not found.");
        if (request.RequestedByUserId != requester.Id || request.Status != OverrideStatus.Draft)
            throw new UnauthorizedAccessException("Only the owner may submit a draft override request.");
        ValidateRequestText(request.Reason, request.DetailedJustification, request.RequestedQuantity);
        var context = await GetAuthorizedRestrictedVehicleAsync(request.VehicleId, request.RequestStationId ?? requester.StationId ?? 0, requesterUserId);
        var stationStamp = await _db.DocumentStamps.FirstOrDefaultAsync(s => s.StationId == request.RequestStationId && !s.IsTradeOfficeStamp && s.IsActive && s.IncludeOnOverrideRequests);
        if (stationStamp is null) throw new InvalidOperationException(StationStampMissingMessage);
        var stationLayouts = stationStamp is null ? new List<StampDocumentLayout>() : await _db.StampDocumentLayouts.Where(l => l.DocumentStampId == stationStamp.Id && l.DocumentType == "OverrideRequest").ToListAsync();
        request.RegistrationNumberSnapshot = context.Vehicle.PlateNumber;
        request.LastRefillDate = context.LastTransaction.TransactionDate;
        request.RestrictionStartedAt = context.LastTransaction.RestrictionStartedAt ?? context.Vehicle.RestrictionStartedAt ?? context.LastTransaction.TransactionDate;
        request.RestrictionEndsAt = context.RestrictionEnd;
        request.RequestStationStampUrlSnapshot = stationStamp?.ImageUrl;
        request.RequestStationStampWidthPxSnapshot = stationStamp?.WidthPx;
        request.RequestStationStampLeftPercentSnapshot = stationStamp?.LeftPercent;
        request.RequestStationStampTopPercentSnapshot = stationStamp?.TopPercent;
        request.RequestStationStampLayoutSnapshot = stationStamp is null ? null : JsonSerializer.Serialize(stationLayouts);
        request.Status = OverrideStatus.Pending;
        request.SubmittedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await _audit.LogAsync(requesterUserId, "OverrideRequest.Submit", $"{request.RequestReferenceNumber}; vehicle {context.Vehicle.PlateNumber}; station #{request.RequestStationId}.");
        await _notifications.SendAsync(NotificationType.OverrideRequested,
            $"Override request {request.RequestReferenceNumber} for vehicle {context.Vehicle.PlateNumber} is pending Super Admin approval.",
            targetRoles: Roles.CanApproveOverrides);
        return request;
    }

    public async Task<OverrideRequest> CancelOverrideRequestAsync(int requestId, string requesterUserId)
    {
        var requester = await GetTradeOfficeRequesterAsync(requesterUserId);
        var request = await _db.OverrideRequests.FirstOrDefaultAsync(r => r.Id == requestId)
            ?? throw new InvalidOperationException("Override request not found.");
        if (request.RequestedByUserId != requester.Id || request.Status is not (OverrideStatus.Draft or OverrideStatus.Pending))
            throw new UnauthorizedAccessException("Only the owner may cancel a draft or pending override request.");
        request.Status = OverrideStatus.Cancelled;
        await _db.SaveChangesAsync();
        await _audit.LogAsync(requesterUserId, "OverrideRequest.Cancel", $"{request.RequestReferenceNumber}; previous status was draft or pending.");
        return request;
    }

    // Compatibility for older callers: create a fully populated draft and submit it immediately.
    public async Task<OverrideRequest> RequestOverrideAsync(int vehicleId, string operatorUserId, string reason, decimal requestedQuantity)
    {
        var last = await _db.FuelTransactions.Where(t => t.VehicleId == vehicleId).OrderByDescending(t => t.TransactionDate).FirstOrDefaultAsync()
            ?? throw new InvalidOperationException("No refill exists to override.");
        var details = reason.Trim().Length < 10 ? $"{reason.Trim()} — supporting operational detail provided by requester." : reason.Trim();
        var request = await CreateDraftAsync(vehicleId, last.StationId, operatorUserId, reason, details, requestedQuantity);
        return await SubmitDraftAsync(request.Id, operatorUserId);
    }

    private async Task<ApplicationUser> GetTradeOfficeRequesterAsync(string userId)
    {
        var requester = await _users.FindByIdAsync(userId);
        if (requester is null || !requester.IsActive || !await _users.IsInRoleAsync(requester, Roles.TradeOfficeController))
            throw new UnauthorizedAccessException("Only an active Trade Office Controller may manage override requests.");
        return requester;
    }

    private async Task<(Vehicle Vehicle, FuelTransaction LastTransaction, DateTime RestrictionEnd)> GetAuthorizedRestrictedVehicleAsync(int vehicleId, int stationId, string requesterUserId)
    {
        var requester = await GetTradeOfficeRequesterAsync(requesterUserId);
        var vehicle = await _db.Vehicles.Include(v => v.VehicleCategory).FirstOrDefaultAsync(v => v.Id == vehicleId)
            ?? throw new InvalidOperationException("Vehicle not found.");
        if (vehicle.Status != VehicleStatus.Active) throw new InvalidOperationException("Vehicle is not active.");
        var last = await _db.FuelTransactions.Where(t => t.VehicleId == vehicleId).OrderByDescending(t => t.TransactionDate).FirstOrDefaultAsync()
            ?? throw new InvalidOperationException("No refill exists to override.");
        if (last.StationId != stationId) throw new InvalidOperationException("The selected station must be the station where the vehicle last refueled. Choose that station and try again.");
        var assigned = requester.StationId == stationId || await _db.AdminStationAssignments.AnyAsync(a => a.UserId == requester.Id && a.StationId == stationId);
        if (!assigned) throw new UnauthorizedAccessException("The selected station is outside this controller's assignment.");
        var end = last.RestrictionEndsAt ?? vehicle.RestrictionEndsAt ?? last.TransactionDate.AddHours(vehicle.VehicleCategory?.RestrictionDurationHours ?? 72);
        if (DateTime.UtcNow >= end) throw new InvalidOperationException("This vehicle is not currently restricted; refueling is already allowed.");
        if (await _db.OverrideRequests.AnyAsync(r => r.VehicleId == vehicleId && r.Status == OverrideStatus.Pending))
            throw new InvalidOperationException("An override request is already pending for this vehicle.");
        return (vehicle, last, end);
    }

    private static void ValidateRequestText(string reason, string detailedJustification, decimal requestedQuantity)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3 || reason.Trim().Length > 500)
            throw new InvalidOperationException("Select a valid override reason.");
        if (string.IsNullOrWhiteSpace(detailedJustification) || detailedJustification.Trim().Length < 10 || detailedJustification.Trim().Length > 5000)
            throw new InvalidOperationException("Detailed justification must be 10 to 5,000 characters.");
        if (requestedQuantity <= 0) throw new InvalidOperationException("Requested quantity must be greater than zero.");
    }

    public async Task<OverrideRequest> ReviewOverrideAsync(int overrideRequestId, string reviewerUserId, bool approve, string? notes, DocumentStamp? approvalStamp = null)
    {
        var reviewer = await _users.FindByIdAsync(reviewerUserId);
        if (reviewer is null || !await _users.IsInRoleAsync(reviewer, Roles.SuperAdministrator)) throw new UnauthorizedAccessException("Only a Super Admin may review override requests.");
        var request = await _db.OverrideRequests
            .Include(r => r.Vehicle)
            .FirstOrDefaultAsync(r => r.Id == overrideRequestId)
            ?? throw new InvalidOperationException("Override request not found.");

        if (request.RequestedByUserId == reviewerUserId)
            throw new InvalidOperationException("A user may not approve or reject their own override request.");
        if (request.Status != OverrideStatus.Pending)
        {
            throw new InvalidOperationException("This override request has already been reviewed.");
        }
        if (string.IsNullOrWhiteSpace(notes) || notes.Trim().Length > 500)
            throw new InvalidOperationException("Decision comments are required and must be 500 characters or fewer.");

        if (approvalStamp is null || !approvalStamp.IsActive || !approvalStamp.IsTradeOfficeStamp)
            throw new InvalidOperationException("An active Trade Office stamp must be configured before recording an official response.");
        if (string.IsNullOrWhiteSpace(request.RequestStationStampUrlSnapshot))
        {
            if (!request.RequestStationId.HasValue) throw new InvalidOperationException("The request has no originating station stamp reference.");
            var stationStamp = await _db.DocumentStamps.FirstOrDefaultAsync(s => s.StationId == request.RequestStationId && !s.IsTradeOfficeStamp && s.IsActive && s.IncludeOnOverrideRequests);
            if (stationStamp is null) throw new InvalidOperationException("An active station stamp configured for override requests is required before approval.");
            var stationLayouts = await _db.StampDocumentLayouts.Where(l => l.DocumentStampId == stationStamp.Id && l.DocumentType == "OverrideRequest").ToListAsync();
            request.RequestStationStampUrlSnapshot = stationStamp.ImageUrl;
            request.RequestStationStampWidthPxSnapshot = stationStamp.WidthPx;
            request.RequestStationStampLeftPercentSnapshot = stationStamp.LeftPercent;
            request.RequestStationStampTopPercentSnapshot = stationStamp.TopPercent;
            request.RequestStationStampLayoutSnapshot = JsonSerializer.Serialize(stationLayouts);
        }
        var responseLayouts = await _db.StampDocumentLayouts.Where(l => l.DocumentStampId == approvalStamp.Id && l.DocumentType == "TradeOfficeResponse").ToListAsync();
        request.Status = approve ? OverrideStatus.Approved : OverrideStatus.Rejected;
        request.ReviewedByUserId = reviewerUserId;
        request.ReviewedAt = DateTime.UtcNow;
        request.ReviewNotes = notes.Trim();
        request.ApprovedByUserId = approve ? reviewerUserId : null;
        request.ApprovalReferenceNumber = $"OVR-{request.Id:D8}";
        request.ApprovalStampLayoutSnapshot = JsonSerializer.Serialize(responseLayouts);
        request.ApprovalStampUrlSnapshot = approvalStamp.ImageUrl;
            request.ApprovalStampWidthPxSnapshot = approvalStamp.WidthPx;
            request.ApprovalStampLeftPercentSnapshot = approvalStamp.LeftPercent;
        request.ApprovalStampTopPercentSnapshot = approvalStamp.TopPercent;

        await _db.SaveChangesAsync();

        await _audit.LogAsync(reviewerUserId,
            approve ? "OverrideRequest.Approve" : "OverrideRequest.Reject",
            $"Request #{request.Id} for vehicle {request.Vehicle?.PlateNumber}; response ref {request.ApprovalReferenceNumber}; status {request.Status}; stamp {request.ApprovalStampUrlSnapshot}. Notes: {notes}");

        await _notifications.SendAsync(
            approve ? NotificationType.OverrideApproved : NotificationType.OverrideRejected,
            $"Override request {request.RequestReferenceNumber} for vehicle {request.Vehicle?.PlateNumber} was {request.Status}. Remarks: {request.ReviewNotes}",
            targetUserId: request.RequestedByUserId);

        return request;
    }

    public async Task MarkOverrideConsumedAsync(int overrideRequestId)
    {
        var request = await _db.OverrideRequests.FindAsync(overrideRequestId);
        if (request is null || request.ConsumedAt.HasValue) return;

        request.ConsumedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
    }
}
