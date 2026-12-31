using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services;
using GasStationSystem.Services.Interfaces;
using GasStationSystem.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Microsoft.AspNetCore.Http;
using System.Text.Json;

namespace GasStationSystem.Controllers;

[Authorize]
public class OverrideController : Controller
{
    private readonly ApplicationDbContext _db;
    private readonly IRefillRestrictionService _restriction;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IStationScopeService _stationScope;
    private readonly IWebHostEnvironment _env;
    private readonly IAuditService _audit;
    private readonly IOverrideDocumentService _overrideDocuments;
    private readonly IOverrideAttachmentService _attachments;
    private readonly ILogger<OverrideController> _logger;

    public OverrideController(ApplicationDbContext db, IRefillRestrictionService restriction, UserManager<ApplicationUser> userManager, IStationScopeService stationScope, IWebHostEnvironment env, IAuditService audit, IOverrideDocumentService overrideDocuments, IOverrideAttachmentService attachments, ILogger<OverrideController> logger)
    {
        _db = db; _restriction = restriction; _userManager = userManager; _stationScope = stationScope; _env = env; _audit = audit; _overrideDocuments = overrideDocuments; _attachments = attachments; _logger = logger;
    }

    [HttpGet, Authorize(Roles = "TradeOfficeController")]
    public IActionResult SearchVehicle() => View("SearchVehicle");

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "TradeOfficeController")]
    public async Task<IActionResult> SearchVehicle(string plateNumber)
    {
        plateNumber = (plateNumber ?? string.Empty).Trim();
        if (plateNumber.Length is < 2 or > 30) { ModelState.AddModelError(nameof(plateNumber), "Enter a valid vehicle plate number."); return View("SearchVehicle"); }
        var vehicle = await _db.Vehicles.FirstOrDefaultAsync(v => v.PlateNumber.ToUpper() == plateNumber.ToUpper());
        if (vehicle is null) { ModelState.AddModelError(nameof(plateNumber), "No registered vehicle matches that plate."); return View("SearchVehicle"); }
        if (!await CanRequestOverrideAsync(vehicle.Id)) { ModelState.AddModelError(nameof(plateNumber), "The vehicle's originating station is outside your assignment or has no refill history."); return View("SearchVehicle"); }
        return RedirectToAction(nameof(Request), new { vehicleId = vehicle.Id });
    }

    // GET: /Override/Request?vehicleId=1 — Trade Office submits a request for an assigned station.
    [HttpGet]
    [Authorize(Roles = "TradeOfficeController")]
    public async Task<IActionResult> Request(int vehicleId)
    {
        var vehicle = await _db.Vehicles.FindAsync(vehicleId);
        if (vehicle is null) return NotFound();
        if (!await CanRequestOverrideAsync(vehicleId)) return Forbid();
        var model = new OverrideRequestViewModel { VehicleId = vehicleId };
        if (!await PrepareRequestFormAsync(model)) return NotFound();
        return View(model);
    }

    // Kept for older links/bookmarks: behaves exactly like "Submit Override Request".
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "TradeOfficeController")]
    public Task<IActionResult> Request(OverrideRequestViewModel model) => ProcessRequestAsync(model, submit: true);

    [HttpGet, Authorize(Roles = "TradeOfficeController")]
    public async Task<IActionResult> EditDraft(int id)
    {
        var userId = _userManager.GetUserId(User)!;
        var request = await _db.OverrideRequests.FirstOrDefaultAsync(r => r.Id == id);
        if (request is null) return NotFound();
        if (request.RequestedByUserId != userId || request.Status != OverrideStatus.Draft) return Forbid();
        var model = new OverrideRequestViewModel { OverrideRequestId = request.Id, VehicleId = request.VehicleId, StationId = request.RequestStationId ?? 0, Reason = request.Reason, DetailedJustification = request.DetailedJustification, RequestedQuantity = request.RequestedQuantity };
        if (!await PrepareRequestFormAsync(model)) return NotFound();
        return View("Request", model);
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "TradeOfficeController")]
    public Task<IActionResult> SaveDraft(OverrideRequestViewModel model) => ProcessRequestAsync(model, submit: false);

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "TradeOfficeController")]
    public Task<IActionResult> SubmitDraft(OverrideRequestViewModel model) => ProcessRequestAsync(model, submit: true);

    // Single pipeline for "Save draft" and "Submit Override Request":
    //   validate -> already-processed check (idempotency) -> read-only pre-flight -> ONE transaction
    //   (create/update the request, store attachments, submit) -> redirect with a success message.
    // Nothing is persisted unless every step succeeds; uploaded files are removed again if anything fails.
    private async Task<IActionResult> ProcessRequestAsync(OverrideRequestViewModel model, bool submit)
    {
        var userId = _userManager.GetUserId(User)!;

        if (model.SubmissionToken == Guid.Empty)
            ModelState.AddModelError(string.Empty, "This form has expired. Reload the page and try again.");
        // The reason is picked from a list; it is validated here because a <select> cannot carry a client-side min-length rule.
        if (!string.IsNullOrWhiteSpace(model.Reason) && !new OverrideRequestViewModel().ReasonOptions.Contains(model.Reason))
            ModelState.AddModelError(nameof(model.Reason), "Select one of the listed override reasons.");
        if (!ModelState.IsValid) return await RedisplayRequestFormAsync(model);

        // 1) The same form was already processed (double click, network retry, back-button resubmit).
        var prior = await _restriction.FindBySubmissionTokenAsync(model.SubmissionToken, userId);
        if (prior is not null) return AlreadyProcessed(prior);

        // 2) Editing an existing draft: it must be the caller's own, and it may already have been submitted.
        OverrideRequest? existing = null;
        if (model.OverrideRequestId.HasValue)
        {
            existing = await _db.OverrideRequests.AsNoTracking().FirstOrDefaultAsync(r => r.Id == model.OverrideRequestId.Value && r.RequestedByUserId == userId);
            if (existing is null) return Forbid();
            if (existing.Status != OverrideStatus.Draft) return AlreadyProcessed(existing);
        }
        var vehicleId = existing?.VehicleId ?? model.VehicleId;
        var uploads = _attachments.NonEmpty(model.SupportingDocuments);

        // 3) Read-only checks that explain problems before anything is written.
        try
        {
            await _restriction.PreflightSubmitAsync(vehicleId, model.StationId, userId, requireStationStamp: submit);
            _attachments.Validate(uploads);
        }
        catch (InvalidOperationException ex) { ModelState.AddModelError(string.Empty, ex.Message); return await RedisplayRequestFormAsync(model); }
        catch (UnauthorizedAccessException) { return Forbid(); }
        if (!await CanRequestOverrideAsync(vehicleId)) return Forbid();

        // 4) Everything is committed together or not at all.
        var savedFiles = new List<string>();
        try
        {
            var strategy = _db.Database.CreateExecutionStrategy();
            var result = await strategy.ExecuteAsync(async () =>
            {
                savedFiles.Clear();
                await using var tx = await _db.Database.BeginTransactionAsync();
                var request = existing is not null
                    ? await _restriction.UpdateDraftAsync(existing.Id, model.StationId, userId, model.Reason, model.DetailedJustification, model.RequestedQuantity)
                    : await _restriction.CreateDraftAsync(vehicleId, model.StationId, userId, model.Reason, model.DetailedJustification, model.RequestedQuantity, model.SubmissionToken);
                savedFiles.AddRange(await _attachments.SaveAsync(request.Id, uploads, userId));
                if (submit) request = await _restriction.SubmitDraftAsync(request.Id, userId);
                await tx.CommitAsync();
                return request;
            });

            TempData["Success"] = submit
                ? $"Request {result.RequestReferenceNumber} was submitted and is now Pending Approval by the Super Admin."
                : $"Draft {result.RequestReferenceNumber} saved.";
            return RedirectToAction(nameof(MyRequests));
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            // A concurrent duplicate POST of the same form won the race: report that request instead of failing.
            _attachments.DeleteFiles(savedFiles);
            _db.ChangeTracker.Clear();
            var winner = await _restriction.FindBySubmissionTokenAsync(model.SubmissionToken, userId);
            if (winner is not null) return AlreadyProcessed(winner);
            _logger.LogWarning(ex, "Override request unique-constraint violation for vehicle {VehicleId}.", vehicleId);
            ModelState.AddModelError(string.Empty, "A matching request was just saved. Check My Requests before trying again.");
            return await RedisplayRequestFormAsync(model);
        }
        catch (InvalidOperationException ex)
        {
            _attachments.DeleteFiles(savedFiles);
            _db.ChangeTracker.Clear();
            ModelState.AddModelError(string.Empty, ex.Message);
            return await RedisplayRequestFormAsync(model);
        }
        catch (UnauthorizedAccessException)
        {
            _attachments.DeleteFiles(savedFiles);
            _db.ChangeTracker.Clear();
            return Forbid();
        }
        catch (DbUpdateException ex)
        {
            _attachments.DeleteFiles(savedFiles);
            _db.ChangeTracker.Clear();
            _logger.LogError(ex, "Override request could not be saved for vehicle {VehicleId} (user {UserId}).", vehicleId, userId);
            ModelState.AddModelError(string.Empty, "The request could not be saved because of a database problem. Nothing was submitted. Please try again; if it keeps failing, contact the system administrator.");
            return await RedisplayRequestFormAsync(model);
        }
    }

    private async Task<IActionResult> RedisplayRequestFormAsync(OverrideRequestViewModel model)
    {
        if (!await PrepareRequestFormAsync(model)) return NotFound();
        return View("Request", model);
    }

    private IActionResult AlreadyProcessed(OverrideRequest request)
    {
        TempData["Success"] = request.Status == OverrideStatus.Draft
            ? $"Draft {request.RequestReferenceNumber} was already saved. No duplicate was created."
            : $"Request {request.RequestReferenceNumber} was already submitted ({(request.Status == OverrideStatus.Pending ? "Pending Approval" : request.Status.ToString())}). No duplicate was created.";
        return RedirectToAction(nameof(MyRequests));
    }

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "TradeOfficeController")]
    public async Task<IActionResult> Cancel(int id)
    {
        try
        {
            var cancelled = await _restriction.CancelOverrideRequestAsync(id, _userManager.GetUserId(User)!);
            TempData["Success"] = $"Request {cancelled.RequestReferenceNumber} cancelled.";
            return RedirectToAction(nameof(MyRequests));
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; return RedirectToAction(nameof(MyRequests)); }
        catch (UnauthorizedAccessException) { return Forbid(); }
    }

    [HttpGet, Authorize(Roles = "SuperAdministrator,TradeOfficeController,Auditor")]
    public async Task<IActionResult> DownloadAttachment(int id)
    {
        var attachment = await _db.OverrideRequestAttachments.Include(a => a.OverrideRequest).FirstOrDefaultAsync(a => a.Id == id);
        if (attachment?.OverrideRequest is null) return NotFound();
        if (!await CanReadRequestAsync(attachment.OverrideRequest)) return Forbid();
        string path;
        try { path = _attachments.GetPath("OverrideAttachments", attachment.StoredFileName); }
        catch (InvalidOperationException) { return NotFound(); }
        if (!System.IO.File.Exists(path)) return NotFound();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(await System.IO.File.ReadAllBytesAsync(path), attachment.ContentType, attachment.OriginalFileName);
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "TradeOfficeController")]
    public async Task<IActionResult> RemoveAttachment(int id)
    {
        var attachment = await _db.OverrideRequestAttachments.Include(a => a.OverrideRequest).FirstOrDefaultAsync(a => a.Id == id);
        if (attachment?.OverrideRequest is null) return NotFound();
        var request = attachment.OverrideRequest;
        if (request.RequestedByUserId != _userManager.GetUserId(User) || request.Status != OverrideStatus.Draft) return Forbid();
        var storedName = attachment.StoredFileName;
        _db.OverrideRequestAttachments.Remove(attachment);
        await _db.SaveChangesAsync();
        var path = _attachments.GetPath("OverrideAttachments", storedName);
        if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
        await _audit.LogAsync(_userManager.GetUserId(User)!, "OverrideRequest.AttachmentRemove", $"{request.RequestReferenceNumber}; attachment {attachment.OriginalFileName} removed from draft.");
        TempData["Success"] = "Supporting document removed from the draft.";
        return RedirectToAction(nameof(EditDraft), new { id = request.Id });
    }

    [HttpGet, Authorize(Roles = "SuperAdministrator,TradeOfficeController,Auditor")]
    public async Task<IActionResult> AuthorizationDocument(int id)
    {
        var request = await LoadDocumentRequest(id);
        if (request is null || request.Status != OverrideStatus.Approved) return NotFound();
        if (!await CanReadRequestAsync(request)) return Forbid();
        var path = await _overrideDocuments.EnsureAuthorizationDocumentAsync(id, _userManager.GetUserId(User) ?? "system");
        if (!System.IO.File.Exists(path)) return NotFound();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(await System.IO.File.ReadAllBytesAsync(path), "application/pdf", $"{request.RequestReferenceNumber}-authorization.pdf");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "TradeOfficeController")]
    public async Task<IActionResult> PreviewRequest(OverrideRequestViewModel model, string paperSize = "A4")
    {
        if (!ModelState.IsValid || !await CanRequestOverrideAsync(model.VehicleId)) return BadRequest("Check your request values and station authorization.");
        var vehicle = await _db.Vehicles.Include(v => v.VehicleCategory).Include(v => v.FuelType).FirstOrDefaultAsync(v => v.Id == model.VehicleId);
        var last = await _db.FuelTransactions.Where(t => t.VehicleId == model.VehicleId).OrderByDescending(t => t.TransactionDate).FirstOrDefaultAsync();
        if (vehicle is null || last is null) return NotFound();
        var station = await _db.Stations.FindAsync(last.StationId);
        var activeEnd = last.RestrictionEndsAt ?? vehicle.RestrictionEndsAt ?? last.TransactionDate.AddHours(vehicle.VehicleCategory?.RestrictionDurationHours ?? 72);
        var stationStamp = await _db.DocumentStamps.FirstOrDefaultAsync(s => s.StationId == last.StationId && !s.IsTradeOfficeStamp && s.IsActive && s.IncludeOnOverrideRequests);
        var layouts = stationStamp is null ? new List<StampDocumentLayout>() : await _db.StampDocumentLayouts.Where(l => l.DocumentStampId == stationStamp.Id && l.DocumentType == "OverrideRequest").ToListAsync();
        var request = new OverrideRequest { Id = 0, VehicleId = vehicle.Id, Vehicle = vehicle, RequestStationId = last.StationId, RequestedByUserId = _userManager.GetUserId(User)!, RequestReferenceNumber = "DRAFT-PREVIEW", RegistrationNumberSnapshot = vehicle.PlateNumber, Reason = model.Reason, DetailedJustification = model.DetailedJustification, RequestedQuantity = model.RequestedQuantity, LastRefillDate = last.TransactionDate, RequestedAt = DateTime.UtcNow, RequestedReleaseAt = DateTime.UtcNow, RestrictionStartedAt = last.RestrictionStartedAt ?? vehicle.RestrictionStartedAt ?? last.TransactionDate, RestrictionEndsAt = activeEnd, Status = OverrideStatus.Draft, RequestStationStampUrlSnapshot = stationStamp?.ImageUrl, RequestStationStampLayoutSnapshot = stationStamp is null ? null : JsonSerializer.Serialize(layouts) };
        ViewBag.StationName = station?.Name ?? "(unknown)";
        ViewBag.RequesterName = (await _userManager.FindByIdAsync(request.RequestedByUserId))?.FullName ?? "(unknown)";
        paperSize = NormalizePaperSize(paperSize);
        ViewBag.PaperSize = paperSize;
        ViewBag.StampLayout = layouts.FirstOrDefault(l => l.PaperSize == paperSize) ?? LegacyLayout(stationStamp?.WidthPx, stationStamp?.LeftPercent, stationStamp?.TopPercent, "OverrideRequest", paperSize);
        ViewBag.Draft = true;
        await _audit.LogAsync(_userManager.GetUserId(User)!, "OverrideRequest.DocumentPreview", $"Vehicle {vehicle.PlateNumber}; station #{last.StationId}; paper {paperSize}; stamp {stationStamp?.ImageUrl ?? "none"}.");
        return View("PreviewRequest", request);
    }

    private async Task<bool> CanRequestOverrideAsync(int vehicleId)
    {
        var vehicle = await _db.Vehicles.Include(v => v.VehicleCategory).FirstOrDefaultAsync(v => v.Id == vehicleId);
        if (vehicle is null || vehicle.Status != VehicleStatus.Active) return false;
        var last = await _db.FuelTransactions.Where(t => t.VehicleId == vehicleId).OrderByDescending(t => t.TransactionDate).FirstOrDefaultAsync();
        if (last is null || !await _stationScope.CanAccessStationAsync(User, last.StationId)) return false;
        var restrictionEnd = last.RestrictionEndsAt ?? vehicle.RestrictionEndsAt ?? last.TransactionDate.AddHours(vehicle.VehicleCategory?.RestrictionDurationHours ?? 72);
        return DateTime.UtcNow < restrictionEnd;
    }

    private async Task<bool> PrepareRequestFormAsync(OverrideRequestViewModel model)
    {
        var vehicle = await _db.Vehicles.Include(v => v.VehicleCategory).Include(v => v.FuelType).FirstOrDefaultAsync(v => v.Id == model.VehicleId);
        if (vehicle is null) return false;
        var last = await _db.FuelTransactions.Where(t => t.VehicleId == vehicle.Id).OrderByDescending(t => t.TransactionDate).FirstOrDefaultAsync();
        if (last is null || !await _stationScope.CanAccessStationAsync(User, last.StationId)) return false;
        var restrictionEnd = last.RestrictionEndsAt ?? vehicle.RestrictionEndsAt ?? last.TransactionDate.AddHours(vehicle.VehicleCategory?.RestrictionDurationHours ?? 72);
        model.PlateNumber = vehicle.PlateNumber;
        model.VehicleCategoryName = vehicle.VehicleCategory?.Name ?? "(unknown)";
        model.FuelTypeName = vehicle.FuelType?.Name ?? "(unknown)";
        model.LastRefillAt = last.TransactionDate;
        model.RestrictionStartedAt = last.RestrictionStartedAt ?? vehicle.RestrictionStartedAt ?? last.TransactionDate;
        model.RestrictionEndsAt = restrictionEnd;
        if (model.StationId <= 0) model.StationId = last.StationId;
        var accessibleIds = await GetControllerStationIdsAsync();
        model.Stations = await _db.Stations.Where(s => accessibleIds.Contains(s.Id)).OrderBy(s => s.Name).Select(s => new StationOption(s.Id, s.Name)).ToListAsync();
        model.ReasonOptions = new() { "Medical emergency", "Government duty", "Operational emergency", "Vehicle replacement", "Other" };
        if (model.SubmissionToken == Guid.Empty)
        {
            model.SubmissionToken = Guid.NewGuid();
            ModelState.Remove(nameof(model.SubmissionToken)); // the hidden field must show the new value, not the stale posted one
        }
        if (model.OverrideRequestId.HasValue)
        {
            var saved = await _db.OverrideRequests.Include(r => r.Attachments).FirstOrDefaultAsync(r => r.Id == model.OverrideRequestId.Value);
            if (saved is not null)
            {
                model.RequestReferenceNumber = saved.RequestReferenceNumber;
                model.ExistingAttachments = saved.Attachments.OrderBy(a => a.UploadedAtUtc).ToList();
            }
        }
        return true;
    }

    private async Task<bool> CanReadRequestAsync(OverrideRequest request)
    {
        var userId = _userManager.GetUserId(User);
        if (userId == request.RequestedByUserId || User.IsInRole(Roles.SuperAdministrator) || User.IsInRole(Roles.Auditor)) return true;
        return request.RequestStationId.HasValue && await _stationScope.CanAccessStationAsync(User, request.RequestStationId.Value);
    }

    private string? WebRootAssetPath(string url) => OverridePdfBuilder.WebRootAssetPath(_env.WebRootPath ?? Path.Combine(_env.ContentRootPath, "wwwroot"), url);

    private async Task<string> EnsureAuthorizationDocumentAsync(int requestId)
        => await _overrideDocuments.EnsureAuthorizationDocumentAsync(requestId, _userManager.GetUserId(User) ?? "system");

    // GET: /Override/Pending — the manager's approval queue (Module 6).
    [HttpGet]
    [Authorize(Roles = "SuperAdministrator")]
    public async Task<IActionResult> Pending()
    {
        var requests = await _db.OverrideRequests.Include(r => r.Vehicle).ThenInclude(v => v!.VehicleCategory).Include(r => r.Attachments)
            .Where(r => r.Status == OverrideStatus.Pending)
            .OrderBy(r => r.SubmittedAt ?? r.RequestedAt).ToListAsync();

        var viewModels = new List<OverrideReviewViewModel>();
        foreach (var r in requests)
        {
            var requester = await _userManager.FindByIdAsync(r.RequestedByUserId);
            var recentRows = await _db.FuelTransactions.Include(t => t.FuelType).Include(t => t.Station)
                .Where(t => t.VehicleId == r.VehicleId).OrderByDescending(t => t.TransactionDate).Take(5).ToListAsync();
            viewModels.Add(new OverrideReviewViewModel
            {
                OverrideRequestId = r.Id,
                RequestReferenceNumber = r.RequestReferenceNumber,
                StationName = r.RequestStationId.HasValue ? await _db.Stations.Where(s => s.Id == r.RequestStationId.Value).Select(s => s.Name).FirstOrDefaultAsync() ?? "(unknown)" : "(unknown)",
                PlateNumber = r.Vehicle?.PlateNumber ?? "(unknown)",
                RequestedByName = requester?.FullName ?? "(unknown)",
                Reason = r.Reason,
                DetailedJustification = r.DetailedJustification,
                Attachments = r.Attachments.ToList(),
                RequestedQuantity = r.RequestedQuantity,
                LastRefillDate = r.LastRefillDate,
                RequestedAt = r.SubmittedAt ?? r.RequestedAt,
                CategoryName = r.Vehicle?.VehicleCategory?.Name ?? "(unknown)",
                RestrictionStartedAt = r.RestrictionStartedAt,
                RestrictionEndsAt = r.RestrictionEndsAt,
                RecentRefuelingHistory = recentRows.Select(t => $"{t.TransactionDate:yyyy-MM-dd HH:mm} UTC · {t.Quantity} L · {t.FuelType?.Name} · {t.Station?.Name}").ToList()
            });
        }

        return View(viewModels);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "SuperAdministrator")]
    public async Task<IActionResult> Approve(int id, string? reviewNotes)
    {
        var userId = _userManager.GetUserId(User)!;
        var pendingRequest = await _db.OverrideRequests.FirstOrDefaultAsync(r => r.Id == id && r.Status == OverrideStatus.Pending);
        if (pendingRequest is null) return NotFound();
        var officeStamp = await _db.DocumentStamps.FirstOrDefaultAsync(s => s.IsTradeOfficeStamp && s.IsActive);
        var stationStamp = pendingRequest.RequestStationId.HasValue
            ? await _db.DocumentStamps.FirstOrDefaultAsync(s => s.StationId == pendingRequest.RequestStationId && !s.IsTradeOfficeStamp && s.IsActive && s.IncludeOnOverrideRequests)
            : null;
        var stationStampUrl = pendingRequest.RequestStationStampUrlSnapshot ?? stationStamp?.ImageUrl;
        var officeStampPath = officeStamp is null ? null : WebRootAssetPath(officeStamp.ImageUrl);
        var stationStampPath = string.IsNullOrWhiteSpace(stationStampUrl) ? null : WebRootAssetPath(stationStampUrl);
        if (officeStamp is null || officeStampPath is null || !System.IO.File.Exists(officeStampPath) || stationStampPath is null || !System.IO.File.Exists(stationStampPath))
        {
            TempData["Error"] = "Approval cannot be recorded until both an active Trade Office stamp and the originating station's override stamp image are configured and available.";
            return RedirectToAction(nameof(Pending));
        }
        OverrideRequest approved;
        try { approved = await _restriction.ReviewOverrideAsync(id, userId, approve: true, reviewNotes, officeStamp); }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; return RedirectToAction(nameof(Pending)); }
        catch (UnauthorizedAccessException) { return Forbid(); }
        try
        {
            await _overrideDocuments.EnsureAuthorizationDocumentAsync(approved.Id, userId);
            TempData["Success"] = $"Override {approved.RequestReferenceNumber} approved and its stamped authorization PDF was generated.";
        }
        catch (Exception)
        {
            TempData["Error"] = $"Override {approved.RequestReferenceNumber} was approved, but the authorization PDF could not be generated. Open the request document from My Override Requests to retry generation.";
        }
        return RedirectToAction(nameof(Pending));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "SuperAdministrator")]
    public async Task<IActionResult> Reject(int id, string? reviewNotes)
    {
        var userId = _userManager.GetUserId(User)!;
        if (!await _db.OverrideRequests.AnyAsync(r => r.Id == id && r.Status == OverrideStatus.Pending)) return NotFound();
        var officeStamp = await _db.DocumentStamps.FirstOrDefaultAsync(s => s.IsTradeOfficeStamp && s.IsActive);
        try { await _restriction.ReviewOverrideAsync(id, userId, approve: false, reviewNotes, officeStamp); }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; return RedirectToAction(nameof(Pending)); }
        catch (UnauthorizedAccessException) { return Forbid(); }
        TempData["Success"] = "Override rejected. The requester has been notified.";
        return RedirectToAction(nameof(Pending));
    }

    private async Task<bool> CanReviewRequestAsync(int requestId)
    {
        var request = await _db.OverrideRequests.FirstOrDefaultAsync(r => r.Id == requestId);
        if (request is null) return false;
        var stationId = request.RequestStationId ?? await _db.FuelTransactions.Where(t => t.VehicleId == request.VehicleId)
            .OrderByDescending(t => t.TransactionDate).Select(t => (int?)t.StationId).FirstOrDefaultAsync();
        if (!stationId.HasValue) return false;
        var assignedStations = await GetControllerStationIdsAsync();
        return assignedStations.Contains(stationId.Value);
    }

    private async Task<List<int>> GetControllerStationIdsAsync()
    {
        var userId = _userManager.GetUserId(User)!;
        var user = await _userManager.FindByIdAsync(userId);
        var ids = await _db.AdminStationAssignments.Where(a => a.UserId == userId).Select(a => a.StationId).ToListAsync();
        if (user?.StationId is int stationId) ids.Add(stationId);
        return ids.Distinct().ToList();
    }

    [HttpGet]
    [Authorize(Roles = "SuperAdministrator,TradeOfficeController,Operator,Auditor")]
    public async Task<IActionResult> PrintRequest(int id, string paperSize = "A4")
    {
        var request = await _db.OverrideRequests.Include(r => r.Vehicle).ThenInclude(v => v!.VehicleCategory).Include(r => r.Vehicle).ThenInclude(v => v!.FuelType).FirstOrDefaultAsync(r => r.Id == id);
        if (request is null) return NotFound();
        var userId = _userManager.GetUserId(User)!;
        var isOwner = request.RequestedByUserId == userId;
        var stationId = request.RequestStationId ?? await _db.FuelTransactions.Where(t => t.VehicleId == request.VehicleId).OrderByDescending(t => t.TransactionDate).Select(t => (int?)t.StationId).FirstOrDefaultAsync();
        var scopedReader = stationId.HasValue && await _stationScope.CanAccessStationAsync(User, stationId.Value);
        var tradeControllerCanRead = User.IsInRole(Roles.TradeOfficeController) && (request.ReviewedByUserId == userId || await CanReviewRequestAsync(id));
        if (!isOwner && !User.IsInRole(Roles.SuperAdministrator) && !User.IsInRole(Roles.Auditor) && !scopedReader && !tradeControllerCanRead) return Forbid();
        ViewBag.StationName = request.RequestStationId.HasValue ? await _db.Stations.Where(s => s.Id == request.RequestStationId.Value).Select(s => s.Name).FirstOrDefaultAsync() : await _db.FuelTransactions.Where(t => t.VehicleId == request.VehicleId).OrderByDescending(t => t.TransactionDate).Select(t => t.Station!.Name).FirstOrDefaultAsync();
        paperSize = NormalizePaperSize(paperSize); ViewBag.PaperSize = paperSize;
        ViewBag.StampLayout = DeserializeLayouts(request.RequestStationStampLayoutSnapshot).FirstOrDefault(l => l.DocumentType == "OverrideRequest" && l.PaperSize == paperSize) ?? LegacyLayout(request.RequestStationStampWidthPxSnapshot, request.RequestStationStampLeftPercentSnapshot, request.RequestStationStampTopPercentSnapshot, "OverrideRequest", paperSize);
        await _audit.LogAsync(userId, "OverrideRequest.DocumentPreview", $"Request #{id}; paper {paperSize}; station stamp snapshot {request.RequestStationStampUrlSnapshot ?? "none"}.");
        return View("PrintRequest", request);
    }

    [HttpGet]
    [Authorize(Roles = "SuperAdministrator,TradeOfficeController,Operator,Auditor")]
    public async Task<IActionResult> PrintApproval(int id, string paperSize = "A4")
    {
        var request = await _db.OverrideRequests.Include(r => r.Vehicle).ThenInclude(v => v!.VehicleCategory).Include(r => r.Vehicle).ThenInclude(v => v!.FuelType).FirstOrDefaultAsync(r => r.Id == id && (r.Status == OverrideStatus.Approved || r.Status == OverrideStatus.Rejected));
        if (request is null) return NotFound();
        var currentUserId = _userManager.GetUserId(User);
        var isOwner = request.RequestedByUserId == currentUserId;
        var assignedReviewer = User.IsInRole(Roles.TradeOfficeController) && (request.ReviewedByUserId == currentUserId || await CanReviewRequestAsync(id));
        var stationAccess = request.RequestStationId.HasValue && await _stationScope.CanAccessStationAsync(User, request.RequestStationId.Value);
        if (!isOwner && !User.IsInRole(Roles.SuperAdministrator) && !User.IsInRole(Roles.Auditor) && !assignedReviewer && !stationAccess) return Forbid();
        ViewBag.ApproverName = (await _userManager.FindByIdAsync(request.ReviewedByUserId ?? ""))?.FullName ?? request.ReviewedByUserId ?? "(unknown)";
        ViewBag.RequesterName = (await _userManager.FindByIdAsync(request.RequestedByUserId))?.FullName ?? request.RequestedByUserId;
        ViewBag.StationName = request.RequestStationId.HasValue ? await _db.Stations.Where(s => s.Id == request.RequestStationId.Value).Select(s => s.Name).FirstOrDefaultAsync() : await _db.FuelTransactions.Where(t => t.VehicleId == request.VehicleId).OrderByDescending(t => t.TransactionDate).Select(t => t.Station!.Name).FirstOrDefaultAsync();
        paperSize = NormalizePaperSize(paperSize); ViewBag.PaperSize = paperSize;
        ViewBag.StampLayout = DeserializeLayouts(request.ApprovalStampLayoutSnapshot).FirstOrDefault(l => l.DocumentType == "TradeOfficeResponse" && l.PaperSize == paperSize) ?? LegacyLayout(request.ApprovalStampWidthPxSnapshot, request.ApprovalStampLeftPercentSnapshot, request.ApprovalStampTopPercentSnapshot, "TradeOfficeResponse", paperSize);
        await _audit.LogAsync(currentUserId ?? "system", "OverrideResponse.DocumentPreview", $"Request #{id}; status {request.Status}; paper {paperSize}; Trade Office stamp snapshot {request.ApprovalStampUrlSnapshot ?? "none"}.");
        return View(request);
    }

    [HttpGet]
    [Authorize(Roles = "SuperAdministrator,TradeOfficeController,Operator,Auditor")]
    public async Task<IActionResult> ExportRequestPdf(int id, string paperSize = "A4")
    {
        var request = await LoadDocumentRequest(id);
        if (request is null) return NotFound();
        var stationId = request.RequestStationId;
        if (request.RequestedByUserId != _userManager.GetUserId(User) && !User.IsInRole(Roles.SuperAdministrator) && !User.IsInRole(Roles.Auditor) && !(stationId.HasValue && await _stationScope.CanAccessStationAsync(User, stationId.Value)) && !(User.IsInRole(Roles.TradeOfficeController) && (request.ReviewedByUserId == _userManager.GetUserId(User) || await CanReviewRequestAsync(id)))) return Forbid();
        var bytes = await _overrideDocuments.BuildRequestDocumentAsync(id, paperSize);
        await _audit.LogAsync(_userManager.GetUserId(User)!, "OverrideRequest.PdfExport", $"Request #{id}; paper {NormalizePaperSize(paperSize)}; stamp snapshot {request.RequestStationStampUrlSnapshot ?? "none"}.");
        return File(bytes, "application/pdf", $"{request.RequestReferenceNumber}-{NormalizePaperSize(paperSize)}.pdf");
    }

    [HttpGet]
    [Authorize(Roles = "SuperAdministrator,TradeOfficeController,Operator,Auditor")]
    public async Task<IActionResult> ExportResponsePdf(int id, string paperSize = "A4")
    {
        var request = await LoadDocumentRequest(id);
        if (request is null || request.Status is not (OverrideStatus.Approved or OverrideStatus.Rejected)) return NotFound();
        var stationId = request.RequestStationId;
        if (request.RequestedByUserId != _userManager.GetUserId(User) && !User.IsInRole(Roles.SuperAdministrator) && !User.IsInRole(Roles.Auditor) && !(stationId.HasValue && await _stationScope.CanAccessStationAsync(User, stationId.Value)) && !(User.IsInRole(Roles.TradeOfficeController) && (request.ReviewedByUserId == _userManager.GetUserId(User) || await CanReviewRequestAsync(id)))) return Forbid();
        var layout = DeserializeLayouts(request.ApprovalStampLayoutSnapshot).FirstOrDefault(l => l.DocumentType == "TradeOfficeResponse" && l.PaperSize == NormalizePaperSize(paperSize)) ?? LegacyLayout(request.ApprovalStampWidthPxSnapshot, request.ApprovalStampLeftPercentSnapshot, request.ApprovalStampTopPercentSnapshot, "TradeOfficeResponse", NormalizePaperSize(paperSize));
        var stationName = stationId.HasValue ? await _db.Stations.Where(s => s.Id == stationId.Value).Select(s => s.Name).FirstOrDefaultAsync() : "(unknown)";
        var requesterName = (await _userManager.FindByIdAsync(request.RequestedByUserId))?.FullName ?? request.RequestedByUserId;
        var reviewerId = request.ReviewedByUserId ?? "";
        var reviewerName = (await _userManager.FindByIdAsync(reviewerId))?.FullName ?? reviewerId;
        var bytes = await BuildOverridePdf(request, layout, request.ApprovalStampUrlSnapshot, request.Status == OverrideStatus.Approved ? "Override Authorization" : "Trade Office Response", request.Status.ToString(), stationName ?? "(unknown)", requesterName, reviewerName, request.Status == OverrideStatus.Approved ? request.RequestStationStampUrlSnapshot : null);
        await _audit.LogAsync(_userManager.GetUserId(User)!, "OverrideResponse.PdfExport", $"Request #{id}; decision {request.Status}; paper {NormalizePaperSize(paperSize)}; stamp snapshot {request.ApprovalStampUrlSnapshot ?? "none"}.");
        return File(bytes, "application/pdf", $"{request.ApprovalReferenceNumber ?? $"OVR-{request.Id:D8}"}-{NormalizePaperSize(paperSize)}.pdf");
    }

    private Task<OverrideRequest?> LoadDocumentRequest(int id) => _db.OverrideRequests.Include(r => r.Vehicle).ThenInclude(v => v!.VehicleCategory).Include(r => r.Vehicle).ThenInclude(v => v!.FuelType).FirstOrDefaultAsync(r => r.Id == id);
    private static string NormalizePaperSize(string? value) => string.Equals(value, "A5", StringComparison.OrdinalIgnoreCase) ? "A5" : "A4";
    private static List<StampDocumentLayout> DeserializeLayouts(string? json) => OverridePdfBuilder.DeserializeLayouts(json);
    private static StampDocumentLayout? LegacyLayout(int? width, int? left, int? top, string documentType, string paper) => OverridePdfBuilder.LegacyLayout(width, left, top, documentType, paper);

    private async Task<byte[]> BuildOverridePdf(OverrideRequest r, StampDocumentLayout? layout, string? stampUrl, string title, string status, string stationName, string requesterName, string? reviewerName, string? secondaryStampUrl = null)
        => await OverridePdfBuilder.BuildAsync(r, layout, stampUrl, title, status, stationName, requesterName, reviewerName, secondaryStampUrl,
            _env.WebRootPath ?? Path.Combine(_env.ContentRootPath, "wwwroot"));

    // GET: /Override/MyRequests — a Station Administrator/Operator's own submitted requests,
    // so they can track status without seeing the full manager queue or other stations' data.
    [HttpGet]
    [Authorize(Roles = "TradeOfficeController")]
    public async Task<IActionResult> MyRequests()
    {
        var userId = _userManager.GetUserId(User)!;

        var requests = await _db.OverrideRequests
            .Include(r => r.Vehicle)
            .Include(r => r.Attachments)
            .Where(r => r.RequestedByUserId == userId)
            .OrderByDescending(r => r.RequestedAt)
            .Take(100)
            .ToListAsync();

        var stationIds = requests.Where(r => r.RequestStationId.HasValue).Select(r => r.RequestStationId!.Value).Distinct().ToList();
        ViewBag.StationNames = await _db.Stations.Where(s => stationIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name);

        return View(requests);
    }

    // GET: /Override/History — full audit trail of overrides, for Auditors/Admins.
    [HttpGet]
    [Authorize(Roles = "Auditor,SuperAdministrator,TradeOfficeController")]
    public async Task<IActionResult> History()
    {
        var query = _db.OverrideRequests.Include(r => r.Vehicle).AsQueryable();
        if (User.IsInRole(Roles.TradeOfficeController) && !User.IsInRole(Roles.SuperAdministrator))
        {
            var userId = _userManager.GetUserId(User)!;
            var stationIds = await GetControllerStationIdsAsync();
            query = query.Where(r => r.RequestedByUserId == userId || (r.RequestStationId.HasValue && stationIds.Contains(r.RequestStationId.Value)));
        }
        return View(await query.OrderByDescending(r => r.RequestedAt).Take(200).ToListAsync());
    }
}
