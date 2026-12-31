using GasStationSystem.Data;
using GasStationSystem.Hubs;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;

namespace GasStationSystem.Services;

public class NotificationService : INotificationService
{
    private readonly ApplicationDbContext _db;
    private readonly IHubContext<NotificationHub> _hub;
    private readonly UserManager<ApplicationUser> _users;

    public NotificationService(ApplicationDbContext db, IHubContext<NotificationHub> hub, UserManager<ApplicationUser> users)
    {
        _db = db;
        _hub = hub;
        _users = users;
    }

    public async Task SendAsync(NotificationType type, string message, string? targetUserId = null, string[]? targetRoles = null)
    {
        var created = DateTime.UtcNow;

        if (targetUserId is null && targetRoles is { Length: > 0 })
        {
            // Role-targeted alerts are stored once per recipient so each person has their own
            // inbox entry and read state (previously these were stored without any recipient).
            var recipientIds = new HashSet<string>();
            foreach (var role in targetRoles)
                foreach (var user in await _users.GetUsersInRoleAsync(role))
                    recipientIds.Add(user.Id);

            var rows = recipientIds.Select(id => new Notification { Type = type, Message = message, TargetUserId = id, CreatedAt = created }).ToList();
            if (rows.Count > 0)
            {
                _db.Notifications.AddRange(rows);
                await _db.SaveChangesAsync();
            }

            var rolePayload = new { Id = rows.FirstOrDefault()?.Id ?? 0, Type = type.ToString(), Message = message, CreatedAt = created };
            foreach (var role in targetRoles)
                await _hub.Clients.Group(role).SendAsync("ReceiveNotification", rolePayload);
            return;
        }

        var notification = new Notification { Type = type, Message = message, TargetUserId = targetUserId, CreatedAt = created };
        _db.Notifications.Add(notification);
        await _db.SaveChangesAsync();

        var payload = new { notification.Id, Type = type.ToString(), Message = message, CreatedAt = notification.CreatedAt };

        if (targetUserId is not null)
            await _hub.Clients.User(targetUserId).SendAsync("ReceiveNotification", payload);
        else
            await _hub.Clients.All.SendAsync("ReceiveNotification", payload);
    }
}
