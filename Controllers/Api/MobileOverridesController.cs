using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services;
using GasStationSystem.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace GasStationSystem.Controllers.Api;

/// <summary>
/// Mobile override workflow. Creation and ownership rules are enforced by
/// IRefillRestrictionService, which is the same engine the web UI uses.
/// </summary>
[Route("api/mobile/overrides")]
[Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme)]
public class MobileOverridesController : MobileApiBaseController
{
    private readonly IRefillRestrictionService _restriction;
    private readonly IOverrideDocumentService _documents;
    private readonly IOverrideAttachmentService _attachments;
    private readonly IWebHostEnvironment _env;

    public MobileOverridesController(ApplicationDbContext db, IStationScopeService stationScope, IAuditService audit,
        UserManager<ApplicationUser> users, IRefillRestrictionService restriction, IOverrideDocumentService documents,
        IOverrideAttachmentService attachments, IWebHostEnvironment env) : base(db, stationScope, audit, users)
    {
        _restriction = restriction; _documents = documents; _attachments = attachments; _env = env;
    }

    private string WebRoot => _env.WebRootPath ?? Path.Combine(_env.ContentRootPath, "wwwroot");

    public sealed record DraftRequest(int VehicleId, int StationId, string Reason, string DetailedJustification, decimal RequestedQuantity, Guid? SubmissionToken);
    public sealed record ReviewRequest(string? ReviewNotes);

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? status, [FromQuery] int? vehicleId, [FromQuery] int? stationId,
        [FromQuery] string? q, [FromQuery] int? take)
    {
        var query = Db.OverrideRequests.AsNoTracking()
            .Include(r => r.Vehicle).ThenInclude(v => v!.VehicleCategory)
            .Include(r => r.Vehicle).ThenInclude(v => v!.FuelType)
            .Include(r => r.Attachments)
            .AsQueryable();

        if (!IsSuperAdmin && !IsAuditor)
        {
            var visible = await VisibleStationIdsAsync();
            if (IsTradeOffice)
            {
                query = visible is null
                    ? query
                    : query.Where(r => r.RequestedByUserId == CurrentUserId
                        || (r.RequestStationId.HasValue && visible.Contains(r.RequestStationId.Value)));
            }
            else
            {
                query = visible is { Count: > 0 }
                    ? query.Where(r => r.RequestStationId.HasValue && visible.Contains(r.RequestStationId.Value))
                    : query.Where(_ => false);
            }
        }

        if (!string.IsNullOrWhiteSpace(status) && !status.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            if (!Enum.TryParse<OverrideStatus>(status, true, out var parsed)) return BadRequestError("Unknown override status.");
            query = query.Where(r => r.Status == parsed);
        }
        if (vehicleId is > 0) query = query.Where(r => r.VehicleId == vehicleId.Value);
        if (stationId is > 0)
        {
            if (!await CanAccessStationAsync(stationId.Value)) return Forbidden();
            query = query.Where(r => r.RequestStationId == stationId.Value);
        }
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToUpperInvariant();
            query = query.Where(r => r.RequestReferenceNumber.ToUpper().Contains(term) || r.Vehicle!.PlateNumber.ToUpper().Contains(term));
        }

        var rows = await query.OrderByDescending(r => r.SubmittedAt ?? r.RequestedAt).Take(PageSize(take, 100, 300)).ToListAsync();
        return Ok(await SummariesAsync(rows));
    }

    [HttpGet("pending")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator)]
    public async Task<IActionResult> Pending([FromQuery] int? take)
    {
        var rows = await Db.OverrideRequests.AsNoTracking()
            .Include(r => r.Vehicle).ThenInclude(v => v!.VehicleCategory)
            .Include(r => r.Vehicle).ThenInclude(v => v!.FuelType)
            .Include(r => r.Attachments)
            .Where(r => r.Status == OverrideStatus.Pending)
            .OrderBy(r => r.SubmittedAt ?? r.RequestedAt)
            .Take(PageSize(take, 100, 300)).ToListAsync();
        return Ok(await SummariesAsync(rows));
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Detail(int id)
    {
        var request = await LoadRequestAsync(id);
        if (request is null) return NotFound();
        if (!await CanReadAsync(request)) return Forbidden();
        return Ok(await DetailPayloadAsync(request));
    }

    [HttpGet("{id:int}/pdf")]
    public async Task<IActionResult> RequestPdf(int id, [FromQuery] string paperSize = "A4")
    {
        var request = await LoadRequestAsync(id);
        if (request is null) return NotFound();
        if (!await CanReadAsync(request)) return Forbidden();
        try
        {
            var bytes = await _documents.BuildRequestDocumentAsync(id, paperSize);
            await WriteAuditAsync("OverrideRequest.PdfExport", $"Request #{id}; paper {OverridePdfBuilder.NormalizePaperSize(paperSize)}; mobile download.");
            return File(bytes, "application/pdf", $"{request.RequestReferenceNumber}-{OverridePdfBuilder.NormalizePaperSize(paperSize)}.pdf");
        }
        catch (InvalidOperationException ex) { return BadRequestError(ex.Message); }
    }

    [HttpGet("{id:int}/authorization-pdf")]
    public async Task<IActionResult> AuthorizationPdf(int id)
    {
        var request = await LoadRequestAsync(id);
        if (request is null || request.Status != OverrideStatus.Approved) return NotFound();
        if (!await CanReadAsync(request)) return Forbidden();
        try
        {
            var path = await _documents.EnsureAuthorizationDocumentAsync(id, CurrentUserId);
            if (!System.IO.File.Exists(path)) return NotFound();
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            return File(await System.IO.File.ReadAllBytesAsync(path), "application/pdf", $"{request.RequestReferenceNumber}-authorization.pdf");
        }
        catch (InvalidOperationException ex) { return BadRequestError(ex.Message); }
    }

    [HttpPost("drafts")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.TradeOfficeController)]
    public async Task<IActionResult> CreateDraft([FromBody] DraftRequest body)
    {
        try
        {
            var request = await _restriction.CreateDraftAsync(body.VehicleId, body.StationId, CurrentUserId,
                body.Reason, body.DetailedJustification, body.RequestedQuantity,
                body.SubmissionToken is null || body.SubmissionToken == Guid.Empty ? null : body.SubmissionToken);
            await WriteAuditAsync("OverrideRequest.MobileCreateDraft", $"{request.RequestReferenceNumber} saved from the mobile app.");
            return Ok(await DetailPayloadAsync(await LoadRequestAsync(request.Id) ?? request));
        }
        catch (InvalidOperationException ex) { return BadRequestError(ex.Message); }
        catch (UnauthorizedAccessException) { return Forbidden(); }
    }

    [HttpPut("{id:int}")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.TradeOfficeController)]
    public async Task<IActionResult> UpdateDraft(int id, [FromBody] DraftRequest body)
    {
        try
        {
            var request = await _restriction.UpdateDraftAsync(id, body.StationId, CurrentUserId, body.Reason, body.DetailedJustification, body.RequestedQuantity);
            return Ok(await DetailPayloadAsync(await LoadRequestAsync(request.Id) ?? request));
        }
        catch (InvalidOperationException ex) { return BadRequestError(ex.Message); }
        catch (UnauthorizedAccessException) { return Forbidden(); }
    }

    [HttpPost("{id:int}/submit")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.TradeOfficeController)]
    public async Task<IActionResult> Submit(int id)
    {
        try
        {
            var request = await _restriction.SubmitDraftAsync(id, CurrentUserId);
            return Ok(await DetailPayloadAsync(await LoadRequestAsync(request.Id) ?? request));
        }
        catch (InvalidOperationException ex) { return BadRequestError(ex.Message); }
        catch (UnauthorizedAccessException) { return Forbidden(); }
    }

    /// <summary>One-shot submit: creates (or updates) a draft, stores supporting documents, and submits atomically.</summary>
    [HttpPost("submit")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.TradeOfficeController)]
    public async Task<IActionResult> SubmitWithAttachments()
    {
        if (!Request.HasFormContentType) return BadRequestError("Send the override request as multipart/form-data.");
        var form = await Request.ReadFormAsync();
        if (!int.TryParse(form["vehicleId"], out var vehicleId) || vehicleId <= 0) return BadRequestError("Select a vehicle.");
        if (!int.TryParse(form["stationId"], out var stationId) || stationId <= 0) return BadRequestError("Select the originating station.");
        if (!decimal.TryParse(form["requestedQuantity"], System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var quantity))
            return BadRequestError("Enter a requested quantity.");
        var reason = form["reason"].ToString();
        var justification = form["detailedJustification"].ToString();
        if (!Guid.TryParse(form["submissionToken"], out var token) || token == Guid.Empty)
            return BadRequestError("This form has expired. Reload the request form and try again.");
        int? draftId = int.TryParse(form["draftId"], out var parsedDraftId) && parsedDraftId > 0 ? parsedDraftId : null;
        var uploads = _attachments.NonEmpty(form.Files);

        var prior = await _restriction.FindBySubmissionTokenAsync(token, CurrentUserId);
        if (prior is not null) return Ok(new { duplicate = true, request = await DetailPayloadAsync(await LoadRequestAsync(prior.Id) ?? prior) });

        OverrideRequest? existing = null;
        if (draftId.HasValue)
        {
            existing = await Db.OverrideRequests.AsNoTracking().FirstOrDefaultAsync(r => r.Id == draftId.Value && r.RequestedByUserId == CurrentUserId);
            if (existing is null) return Forbidden();
            if (existing.Status != OverrideStatus.Draft) return ConflictError($"Request {existing.RequestReferenceNumber} was already processed.");
            vehicleId = existing.VehicleId;
        }

        try
        {
            await _restriction.PreflightSubmitAsync(vehicleId, stationId, CurrentUserId);
            _attachments.Validate(uploads);
        }
        catch (InvalidOperationException ex) { return BadRequestError(ex.Message); }
        catch (UnauthorizedAccessException) { return Forbidden(); }

        var savedFiles = new List<string>();
        try
        {
            var strategy = Db.Database.CreateExecutionStrategy();
            var request = await strategy.ExecuteAsync(async () =>
            {
                savedFiles.Clear();
                await using var tx = await Db.Database.BeginTransactionAsync();
                var row = existing is not null
                    ? await _restriction.UpdateDraftAsync(existing.Id, stationId, CurrentUserId, reason, justification, quantity)
                    : await _restriction.CreateDraftAsync(vehicleId, stationId, CurrentUserId, reason, justification, quantity, token);
                savedFiles.AddRange(await _attachments.SaveAsync(row.Id, uploads, CurrentUserId));
                row = await _restriction.SubmitDraftAsync(row.Id, CurrentUserId);
                await tx.CommitAsync();
                return row;
            });
            Db.ChangeTracker.Clear();
            var loaded = await LoadRequestAsync(request.Id) ?? request;
            return Ok(new { duplicate = false, request = await DetailPayloadAsync(loaded) });
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            _attachments.DeleteFiles(savedFiles);
            Db.ChangeTracker.Clear();
            var winner = await _restriction.FindBySubmissionTokenAsync(token, CurrentUserId);
            return winner is null
                ? ConflictError("A matching request was just saved. Refresh your requests before retrying.")
                : Ok(new { duplicate = true, request = await DetailPayloadAsync(await LoadRequestAsync(winner.Id) ?? winner) });
        }
        catch (InvalidOperationException ex)
        {
            _attachments.DeleteFiles(savedFiles);
            Db.ChangeTracker.Clear();
            return BadRequestError(ex.Message);
        }
        catch (UnauthorizedAccessException)
        {
            _attachments.DeleteFiles(savedFiles);
            Db.ChangeTracker.Clear();
            return Forbidden();
        }
    }

    [HttpPost("{id:int}/cancel")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.TradeOfficeController)]
    public async Task<IActionResult> Cancel(int id)
    {
        try
        {
            var request = await _restriction.CancelOverrideRequestAsync(id, CurrentUserId);
            return Ok(await DetailPayloadAsync(await LoadRequestAsync(request.Id) ?? request));
        }
        catch (InvalidOperationException ex) { return BadRequestError(ex.Message); }
        catch (UnauthorizedAccessException) { return Forbidden(); }
    }

    [HttpPost("{id:int}/attachments")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.TradeOfficeController)]
    public async Task<IActionResult> UploadAttachment(int id)
    {
        if (!Request.HasFormContentType) return BadRequestError("Send the supporting documents as multipart/form-data.");
        var request = await Db.OverrideRequests.Include(r => r.Attachments).FirstOrDefaultAsync(r => r.Id == id);
        if (request is null) return NotFound();
        if (request.RequestedByUserId != CurrentUserId || request.Status != OverrideStatus.Draft) return Forbidden();
        var uploads = _attachments.NonEmpty(Request.Form.Files);
        try
        {
            await _attachments.SaveAsync(id, uploads, CurrentUserId);
        }
        catch (InvalidOperationException ex) { return BadRequestError(ex.Message); }
        catch (UnauthorizedAccessException) { return Forbidden(); }
        var attachments = await Db.OverrideRequestAttachments.AsNoTracking().Where(a => a.OverrideRequestId == id)
            .OrderBy(a => a.Id).Select(a => new { a.Id, a.OriginalFileName, a.ContentType, a.FileSizeBytes, a.UploadedAtUtc }).ToListAsync();
        return Ok(attachments);
    }

    [HttpGet("attachments/{attachmentId:int}")]
    public async Task<IActionResult> DownloadAttachment(int attachmentId)
    {
        var attachment = await Db.OverrideRequestAttachments.AsNoTracking().FirstOrDefaultAsync(a => a.Id == attachmentId);
        if (attachment is null) return NotFound();
        var request = await Db.OverrideRequests.AsNoTracking().FirstOrDefaultAsync(r => r.Id == attachment.OverrideRequestId);
        if (request is null || !await CanReadAsync(request)) return Forbidden();
        string path;
        try { path = _attachments.GetPath("OverrideAttachments", attachment.StoredFileName); }
        catch (InvalidOperationException) { return NotFound(); }
        if (!System.IO.File.Exists(path)) return NotFound();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        await WriteAuditAsync("OverrideRequest.AttachmentDownload", $"{request.RequestReferenceNumber}; {attachment.OriginalFileName} downloaded from the mobile app.");
        return File(await System.IO.File.ReadAllBytesAsync(path), attachment.ContentType, attachment.OriginalFileName);
    }

    [HttpDelete("attachments/{attachmentId:int}")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.TradeOfficeController)]
    public async Task<IActionResult> RemoveAttachment(int attachmentId)
    {
        var attachment = await Db.OverrideRequestAttachments.Include(a => a.OverrideRequest).FirstOrDefaultAsync(a => a.Id == attachmentId);
        if (attachment?.OverrideRequest is null) return NotFound();
        var request = attachment.OverrideRequest;
        if (request.RequestedByUserId != CurrentUserId || request.Status != OverrideStatus.Draft) return Forbidden();
        var storedName = attachment.StoredFileName;
        var originalName = attachment.OriginalFileName;
        Db.OverrideRequestAttachments.Remove(attachment);
        await Db.SaveChangesAsync();
        _attachments.DeleteFiles(new[] { _attachments.GetPath("OverrideAttachments", storedName) });
        await WriteAuditAsync("OverrideRequest.AttachmentRemove", $"{request.RequestReferenceNumber}; attachment {originalName} removed from draft.");
        return NoContent();
    }

    [HttpPost("{id:int}/approve")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator)]
    public Task<IActionResult> Approve(int id, [FromBody] ReviewRequest body) => ReviewAsync(id, body, approve: true);

    [HttpPost("{id:int}/reject")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator)]
    public Task<IActionResult> Reject(int id, [FromBody] ReviewRequest body) => ReviewAsync(id, body, approve: false);

    private async Task<IActionResult> ReviewAsync(int id, ReviewRequest body, bool approve)
    {
        var request = await Db.OverrideRequests.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id && r.Status == OverrideStatus.Pending);
        if (request is null) return NotFound();
        var officeStamp = await Db.DocumentStamps.FirstOrDefaultAsync(s => s.IsTradeOfficeStamp && s.IsActive);
        if (approve)
        {
            var stationStamp = request.RequestStationId.HasValue
                ? await Db.DocumentStamps.FirstOrDefaultAsync(s => s.StationId == request.RequestStationId && !s.IsTradeOfficeStamp && s.IsActive && s.IncludeOnOverrideRequests)
                : null;
            var stationStampUrl = request.RequestStationStampUrlSnapshot ?? stationStamp?.ImageUrl;
            if (officeStamp is null || !StampFileExists(officeStamp.ImageUrl) || !StampFileExists(stationStampUrl))
                return BadRequestError("Approval cannot be recorded until both an active Trade Office stamp and the originating station's override stamp image are configured and available.");
        }
        try
        {
            var reviewed = await _restriction.ReviewOverrideAsync(id, CurrentUserId, approve, body.ReviewNotes, officeStamp);
            var generated = false;
            string? warning = null;
            if (approve)
            {
                try { await _documents.EnsureAuthorizationDocumentAsync(reviewed.Id, CurrentUserId); generated = true; }
                catch (Exception) { warning = "The override was approved, but the stamped authorization PDF could not be generated. Retry the document download later."; }
            }
            Db.ChangeTracker.Clear();
            var payload = await DetailPayloadAsync(await LoadRequestAsync(id) ?? reviewed);
            return Ok(new { authorizationDocumentGenerated = generated, warning, request = payload });
        }
        catch (InvalidOperationException ex) { return BadRequestError(ex.Message); }
        catch (UnauthorizedAccessException) { return Forbidden(); }
    }

    private bool StampFileExists(string? url)
    {
        var path = OverridePdfBuilder.WebRootAssetPath(WebRoot, url ?? string.Empty);
        return path is not null && System.IO.File.Exists(path);
    }

    private Task<OverrideRequest?> LoadRequestAsync(int id) => Db.OverrideRequests
        .Include(r => r.Vehicle).ThenInclude(v => v!.VehicleCategory)
        .Include(r => r.Vehicle).ThenInclude(v => v!.FuelType)
        .Include(r => r.Attachments)
        .FirstOrDefaultAsync(r => r.Id == id);

    private async Task<bool> CanReadAsync(OverrideRequest request)
    {
        if (IsSuperAdmin || IsAuditor) return true;
        if (request.RequestedByUserId == CurrentUserId) return true;
        return request.RequestStationId.HasValue && await CanAccessStationAsync(request.RequestStationId.Value);
    }

    private async Task<List<object>> SummariesAsync(List<OverrideRequest> rows)
    {
        var userIds = rows.SelectMany(r => new[] { r.RequestedByUserId, r.ReviewedByUserId }).Where(x => !string.IsNullOrEmpty(x)).Distinct().ToList();
        var names = await Db.Users.Where(u => userIds.Contains(u.Id)).Select(u => new { u.Id, u.FullName }).ToDictionaryAsync(u => u.Id, u => u.FullName);
        var stationIds = rows.Where(r => r.RequestStationId.HasValue).Select(r => r.RequestStationId!.Value).Distinct().ToList();
        var stations = await Db.Stations.Where(s => stationIds.Contains(s.Id)).Select(s => new { s.Id, s.Name }).ToDictionaryAsync(s => s.Id, s => s.Name);
        return rows.Select(r => (object)new
        {
            r.Id,
            r.RequestReferenceNumber,
            status = r.Status.ToString(),
            r.VehicleId,
            plateNumber = r.Vehicle?.PlateNumber,
            categoryName = r.Vehicle?.VehicleCategory?.Name,
            fuelTypeName = r.Vehicle?.FuelType?.Name,
            stationId = r.RequestStationId,
            stationName = r.RequestStationId.HasValue && stations.TryGetValue(r.RequestStationId.Value, out var sn) ? sn : null,
            r.RequestedQuantity,
            r.Reason,
            r.RequestedAt,
            r.SubmittedAt,
            r.ReviewedAt,
            r.ConsumedAt,
            isConsumed = r.ConsumedAt.HasValue,
            hasAuthorizationDocument = !string.IsNullOrEmpty(r.AuthorizationDocumentFileName),
            attachmentCount = r.Attachments.Count,
            requesterName = names.TryGetValue(r.RequestedByUserId, out var rn) ? rn : r.RequestedByUserId,
            reviewerName = r.ReviewedByUserId is not null && names.TryGetValue(r.ReviewedByUserId, out var vn) ? vn : r.ReviewedByUserId
        }).ToList();
    }

    private async Task<object> DetailPayloadAsync(OverrideRequest r)
    {
        var stationName = r.RequestStationId.HasValue
            ? await Db.Stations.Where(s => s.Id == r.RequestStationId.Value).Select(s => s.Name).FirstOrDefaultAsync()
            : null;
        var requesterName = await Db.Users.Where(u => u.Id == r.RequestedByUserId).Select(u => u.FullName).FirstOrDefaultAsync() ?? r.RequestedByUserId;
        var reviewerName = string.IsNullOrEmpty(r.ReviewedByUserId)
            ? null
            : await Db.Users.Where(u => u.Id == r.ReviewedByUserId).Select(u => u.FullName).FirstOrDefaultAsync() ?? r.ReviewedByUserId;

        var recent = await Db.FuelTransactions.AsNoTracking()
            .Include(t => t.FuelType).Include(t => t.Station)
            .Where(t => t.VehicleId == r.VehicleId)
            .OrderByDescending(t => t.TransactionDate).Take(5).ToListAsync();

        var canManageOwn = IsTradeOffice && r.RequestedByUserId == CurrentUserId;
        return new
        {
            r.Id,
            r.RequestReferenceNumber,
            status = r.Status.ToString(),
            vehicle = new
            {
                r.VehicleId,
                plateNumber = r.Vehicle?.PlateNumber,
                categoryName = r.Vehicle?.VehicleCategory?.Name,
                fuelTypeName = r.Vehicle?.FuelType?.Name,
                maximumFuelLimit = r.Vehicle?.MaximumFuelLimit ?? 0m
            },
            stationId = r.RequestStationId,
            stationName,
            requesterName,
            reviewerName,
            r.Reason,
            r.DetailedJustification,
            requestedQuantity = r.RequestedQuantity,
            r.LastRefillDate,
            r.RequestedAt,
            r.SubmittedAt,
            r.RequestedReleaseAt,
            r.RestrictionStartedAt,
            r.RestrictionEndsAt,
            r.ReviewedAt,
            r.ReviewNotes,
            r.ApprovalReferenceNumber,
            approvalStampUrl = r.ApprovalStampUrlSnapshot,
            stationStampUrl = r.RequestStationStampUrlSnapshot,
            r.ConsumedAt,
            isConsumed = r.ConsumedAt.HasValue,
            hasAuthorizationDocument = !string.IsNullOrEmpty(r.AuthorizationDocumentFileName),
            attachments = r.Attachments.OrderBy(a => a.Id).Select(a => new { a.Id, a.OriginalFileName, a.ContentType, a.FileSizeBytes, a.UploadedAtUtc }),
            recentRefuelings = recent.Select(t => new
            {
                t.Id, t.TransactionDate, t.Quantity, fuelType = t.FuelType?.Name, station = t.Station?.Name, t.StationId
            }),
            canEdit = canManageOwn && r.Status == OverrideStatus.Draft,
            canCancel = canManageOwn && (r.Status == OverrideStatus.Draft || r.Status == OverrideStatus.Pending),
            canApprove = IsSuperAdmin && r.Status == OverrideStatus.Pending && r.RequestedByUserId != CurrentUserId,
            canDownloadAuthorization = r.Status == OverrideStatus.Approved
        };
    }
}
