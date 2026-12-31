using GasStationSystem.Models;

namespace GasStationSystem.Services.Interfaces;

public interface INotificationService
{
    /// <summary>
    /// Persists a Notification record and pushes it live over SignalR.
    /// Pass targetUserId for a specific user, or null + targetRoles to broadcast to a role group.
    /// </summary>
    Task SendAsync(NotificationType type, string message, string? targetUserId = null, string[]? targetRoles = null);
}
