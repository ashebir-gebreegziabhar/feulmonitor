using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;

namespace GasStationSystem.Services;

public class AuditService : IAuditService
{
    private readonly ApplicationDbContext _db;

    public AuditService(ApplicationDbContext db)
    {
        _db = db;
    }

    // Audit entries are pure inserts — Module 11 requires these records are never
    // updated or deleted, so no other method on this service performs writes.
    public async Task LogAsync(string userId, string action, string? details = null, string? ipAddress = null)
    {
        _db.AuditLogs.Add(new AuditLog
        {
            UserId = userId,
            Action = action,
            Details = details,
            IpAddress = ipAddress,
            Timestamp = DateTime.UtcNow
        });

        await _db.SaveChangesAsync();
    }
}
