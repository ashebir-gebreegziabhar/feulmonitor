namespace GasStationSystem.Services.Interfaces;

public interface IAuditService
{
    Task LogAsync(string userId, string action, string? details = null, string? ipAddress = null);
}
