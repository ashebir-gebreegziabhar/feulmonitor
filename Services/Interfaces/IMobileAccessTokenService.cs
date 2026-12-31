using System.Security.Claims;
using GasStationSystem.Models;

namespace GasStationSystem.Services.Interfaces;

public sealed record IssuedMobileAccessToken(string AccessToken, DateTime ExpiresAtUtc, Guid SessionId);

public interface IMobileAccessTokenService
{
    Task<IssuedMobileAccessToken> IssueAsync(ApplicationUser user, string? ipAddress);
    Task RevokeAsync(Guid sessionId, string userId);
    Task RevokeAllAsync(string userId, Guid? exceptSessionId = null);
}
