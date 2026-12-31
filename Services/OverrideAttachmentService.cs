using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Services;

public class OverrideAttachmentService : IOverrideAttachmentService
{
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase) { ".pdf", ".jpg", ".jpeg", ".png", ".docx", ".xlsx" };

    private readonly ApplicationDbContext _db;
    private readonly IAuditService _audit;
    private readonly IWebHostEnvironment _env;

    public OverrideAttachmentService(ApplicationDbContext db, IAuditService audit, IWebHostEnvironment env)
    { _db = db; _audit = audit; _env = env; }

    public IReadOnlyList<IFormFile> NonEmpty(IEnumerable<IFormFile>? uploads) =>
        uploads?.Where(f => f is not null && f.Length > 0).ToList() ?? new List<IFormFile>();

    public void Validate(IReadOnlyCollection<IFormFile> files)
    {
        if (files.Count == 0) return;
        const long maxFileBytes = 10 * 1024 * 1024;
        if (files.Count > 5) throw new InvalidOperationException("Upload no more than five supporting documents at a time.");
        if (files.Sum(f => f.Length) > 20 * 1024 * 1024) throw new InvalidOperationException("The total upload size for one submission must be 20 MB or less.");
        foreach (var file in files)
        {
            if (!AllowedExtensions.Contains(Path.GetExtension(file.FileName))) throw new InvalidOperationException("Supported file types are PDF, JPG, PNG, DOCX, and XLSX.");
            if (file.Length > maxFileBytes) throw new InvalidOperationException("Each supporting document must be 10 MB or smaller.");
            if (string.IsNullOrWhiteSpace(Path.GetFileName(file.FileName))) throw new InvalidOperationException("A supporting document needs a valid filename.");
        }
    }

    public async Task<List<string>> SaveAsync(int requestId, IReadOnlyCollection<IFormFile> uploads, string userId)
    {
        var files = NonEmpty(uploads);
        var savedPaths = new List<string>();
        if (files.Count == 0) return savedPaths;
        Validate(files);
        var request = await _db.OverrideRequests.Include(r => r.Attachments).FirstOrDefaultAsync(r => r.Id == requestId)
            ?? throw new InvalidOperationException("Override request not found.");
        if (request.RequestedByUserId != userId || request.Status != OverrideStatus.Draft)
            throw new UnauthorizedAccessException("Supporting files can only be added to your own draft request.");
        if (request.Attachments.Count + files.Count > 10) throw new InvalidOperationException("An override request may contain no more than ten supporting documents.");
        try
        {
            foreach (var file in files)
            {
                var extension = Path.GetExtension(file.FileName);
                var originalName = Path.GetFileName(file.FileName);
                if (originalName.Length > 255) originalName = originalName[^255..];
                var storedName = $"{Guid.NewGuid():N}{extension.ToLowerInvariant()}";
                var path = GetPath("OverrideAttachments", storedName);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    await file.CopyToAsync(stream);
                savedPaths.Add(path);
                _db.OverrideRequestAttachments.Add(new OverrideRequestAttachment
                {
                    OverrideRequestId = request.Id,
                    OriginalFileName = originalName,
                    StoredFileName = storedName,
                    ContentType = ContentTypeFor(extension),
                    FileSizeBytes = file.Length,
                    UploadedByUserId = userId,
                    UploadedAtUtc = DateTime.UtcNow
                });
            }
            await _db.SaveChangesAsync();
        }
        catch
        {
            DeleteFiles(savedPaths);
            throw;
        }
        await _audit.LogAsync(userId, "OverrideRequest.AttachmentUpload", $"{request.RequestReferenceNumber}; uploaded {files.Count} supporting document(s).");
        return savedPaths;
    }

    public void DeleteFiles(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (IOException) { /* best effort: an unreferenced upload is harmless */ }
        }
    }

    public string GetPath(string bucket, string fileName)
    {
        var root = Path.GetFullPath(Path.Combine(_env.ContentRootPath, "App_Data", bucket));
        var path = Path.GetFullPath(Path.Combine(root, Path.GetFileName(fileName)));
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidOperationException("Invalid private file path.");
        return path;
    }

    public static string ContentTypeFor(string extension) => extension.ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        _ => "application/octet-stream"
    };
}
