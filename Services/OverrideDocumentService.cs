using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Services;

public class OverrideDocumentService : IOverrideDocumentService
{
    private readonly ApplicationDbContext _db;
    private readonly IAuditService _audit;
    private readonly IWebHostEnvironment _env;

    public OverrideDocumentService(ApplicationDbContext db, IAuditService audit, IWebHostEnvironment env)
    { _db = db; _audit = audit; _env = env; }

    private string WebRoot => _env.WebRootPath ?? Path.Combine(_env.ContentRootPath, "wwwroot");

    private string PrivateFilePath(string bucket, string fileName)
    {
        var root = Path.GetFullPath(Path.Combine(_env.ContentRootPath, "App_Data", bucket));
        var path = Path.GetFullPath(Path.Combine(root, Path.GetFileName(fileName)));
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidOperationException("Invalid private file path.");
        return path;
    }

    private Task<OverrideRequest?> LoadRequestAsync(int id) => _db.OverrideRequests
        .Include(r => r.Vehicle).ThenInclude(v => v!.VehicleCategory)
        .Include(r => r.Vehicle).ThenInclude(v => v!.FuelType)
        .FirstOrDefaultAsync(r => r.Id == id);

    private async Task<(string StationName, string RequesterName, string? ReviewerName)> NamesAsync(OverrideRequest request)
    {
        var stationName = request.RequestStationId.HasValue
            ? await _db.Stations.Where(s => s.Id == request.RequestStationId.Value).Select(s => s.Name).FirstOrDefaultAsync()
            : null;
        var requesterName = await _db.Users.Where(u => u.Id == request.RequestedByUserId).Select(u => u.FullName).FirstOrDefaultAsync()
            ?? request.RequestedByUserId;
        var reviewerName = string.IsNullOrEmpty(request.ReviewedByUserId)
            ? null
            : await _db.Users.Where(u => u.Id == request.ReviewedByUserId).Select(u => u.FullName).FirstOrDefaultAsync();
        return (stationName ?? "(unknown)", requesterName, reviewerName ?? request.ReviewedByUserId);
    }

    public async Task<string> EnsureAuthorizationDocumentAsync(int requestId, string actorUserId)
    {
        var request = await LoadRequestAsync(requestId) ?? throw new InvalidOperationException("Override request not found.");
        if (request.Status != OverrideStatus.Approved) throw new InvalidOperationException("An authorization document is only available for approved requests.");
        var reference = new string(request.RequestReferenceNumber.Where(c => char.IsLetterOrDigit(c) || c == '-').ToArray());
        var fileName = request.AuthorizationDocumentFileName ?? $"{reference}-authorization.pdf";
        var path = PrivateFilePath("OverrideAuthorizations", fileName);
        if (File.Exists(path)) return path;

        var layout = OverridePdfBuilder.DeserializeLayouts(request.ApprovalStampLayoutSnapshot).FirstOrDefault(l => l.DocumentType == "TradeOfficeResponse" && l.PaperSize == "A4")
            ?? OverridePdfBuilder.LegacyLayout(request.ApprovalStampWidthPxSnapshot, request.ApprovalStampLeftPercentSnapshot, request.ApprovalStampTopPercentSnapshot, "TradeOfficeResponse", "A4");
        var (stationName, requesterName, reviewerName) = await NamesAsync(request);
        var bytes = await OverridePdfBuilder.BuildAsync(request, layout, request.ApprovalStampUrlSnapshot, "Override Authorization", "Approved",
            stationName, requesterName, reviewerName, request.RequestStationStampUrlSnapshot, WebRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, bytes);
        request.AuthorizationDocumentFileName = fileName;
        await _db.SaveChangesAsync();
        await _audit.LogAsync(actorUserId, "OverrideAuthorization.Generate",
            $"{request.RequestReferenceNumber}; authorization PDF generated with Trade Office and station stamp snapshots.");
        return path;
    }

    public async Task<byte[]> BuildRequestDocumentAsync(int requestId, string? paperSize)
    {
        var request = await LoadRequestAsync(requestId) ?? throw new InvalidOperationException("Override request not found.");
        paperSize = OverridePdfBuilder.NormalizePaperSize(paperSize);
        var layout = OverridePdfBuilder.DeserializeLayouts(request.RequestStationStampLayoutSnapshot)
                .FirstOrDefault(l => l.DocumentType == "OverrideRequest" && l.PaperSize == paperSize)
            ?? OverridePdfBuilder.LegacyLayout(request.RequestStationStampWidthPxSnapshot, request.RequestStationStampLeftPercentSnapshot,
                request.RequestStationStampTopPercentSnapshot, "OverrideRequest", paperSize);
        var (stationName, requesterName, _) = await NamesAsync(request);
        return await OverridePdfBuilder.BuildAsync(request, layout, request.RequestStationStampUrlSnapshot, "Override Request",
            request.Status.ToString(), stationName, requesterName, null, null, WebRoot);
    }
}
