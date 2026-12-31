using GasStationSystem.Models;
using GasStationSystem.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace GasStationSystem.Hubs;

// Accepts both the web cookie and the mobile bearer token so the Flutter client can
// receive the same live notifications as the website.
[Authorize(AuthenticationSchemes = "Identity.Application," + MobileBearerDefaults.Scheme)]
public class NotificationHub : Hub
{
    // The server places each connection into the groups of the roles the authenticated user
    // actually holds. Clients can no longer choose their own group, so a user cannot subscribe
    // to another role's alerts (e.g. Super Admin override notifications).
    public override async Task OnConnectedAsync()
    {
        foreach (var role in Roles.All)
        {
            if (Context.User?.IsInRole(role) == true)
                await Groups.AddToGroupAsync(Context.ConnectionId, role);
        }
        await base.OnConnectedAsync();
    }
}
