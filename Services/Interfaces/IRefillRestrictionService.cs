using GasStationSystem.Models;

namespace GasStationSystem.Services.Interfaces;

public class RefillEligibilityResult
{
    public bool IsAllowed { get; set; }
    public Vehicle? Vehicle { get; set; }
    public FuelTransaction? LastTransaction { get; set; }
    public TimeSpan? TimeRemaining { get; set; }
    public string Message { get; set; } = string.Empty;

    // Set when this refill is allowed specifically because of an approved,
    // not-yet-consumed override request (Feature 1) rather than the 72h window
    // having simply passed. FuelTransactionsController uses this to mark the
    // override consumed once the sale is actually recorded.
    public int? AppliedOverrideRequestId { get; set; }
}

public interface IRefillRestrictionService
{
    /// <summary>
    /// Core Module 5 logic: given a plate number, determines whether the vehicle
    /// may refuel now, or must wait out the remainder of the 72-hour window.
    /// </summary>
    Task<RefillEligibilityResult> CheckEligibilityAsync(string plateNumber, string? operatorUserId = null);

    /// <summary>
    /// Creates and edits requester-owned drafts, submits them to the Super Admin queue,
    /// or cancels them before a decision.
    /// </summary>
    Task<OverrideRequest> CreateDraftAsync(int vehicleId, int stationId, string requesterUserId, string reason, string detailedJustification, decimal requestedQuantity, Guid? submissionToken = null);
    /// <summary>Checks, without writing anything, that the controller may submit an override for this vehicle/station (restriction active, no pending request, station stamp configured).</summary>
    Task PreflightSubmitAsync(int vehicleId, int stationId, string requesterUserId, bool requireStationStamp = true);
    /// <summary>Returns the request this requester already created with the given form token, if any (idempotent resubmits).</summary>
    Task<OverrideRequest?> FindBySubmissionTokenAsync(Guid submissionToken, string requesterUserId);
    Task<OverrideRequest> UpdateDraftAsync(int requestId, int stationId, string requesterUserId, string reason, string detailedJustification, decimal requestedQuantity);
    Task<OverrideRequest> SubmitDraftAsync(int requestId, string requesterUserId);
    Task<OverrideRequest> CancelOverrideRequestAsync(int requestId, string requesterUserId);
    Task<OverrideRequest> RequestOverrideAsync(int vehicleId, string operatorUserId, string reason, decimal requestedQuantity);

    /// <summary>
    /// Module 6: a Manager/Administrator approves or rejects a pending override request.
    /// </summary>
    Task<OverrideRequest> ReviewOverrideAsync(int overrideRequestId, string reviewerUserId, bool approve, string? notes, DocumentStamp? approvalStamp = null);

    /// <summary>
    /// Feature 1: called once the refill authorized by an approved override is actually
    /// recorded. After this, the vehicle automatically returns to the normal 72-hour
    /// policy — this override cannot be reused for a future refill.
    /// </summary>
    Task MarkOverrideConsumedAsync(int overrideRequestId);
}
