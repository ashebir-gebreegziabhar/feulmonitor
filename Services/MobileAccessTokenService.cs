using System.Security.Cryptography;
using System.Text;
using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Services;

public sealed class MobileAccessTokenService : IMobileAccessTokenService
{
    private readonly ApplicationDbContext _db;
    private readonly IConfiguration _configuration;

    public MobileAccessTokenService(ApplicationDbContext db, IConfiguration configuration)
    {
        _db = db;
        _configuration = configuration;
    }

    public async Task<IssuedMobileAccessToken> IssueAsync(ApplicationUser user, string? ipAddress)
    {
        var configuredMinutes = _configuration.GetValue<int?>("MobileAuth:AccessTokenMinutes") ?? 30;
        var lifetimeMinutes = Math.Clamp(configuredMinutes, 5, 1440);
        var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(48));
        var expires = DateTime.UtcNow.AddMinutes(lifetimeMinutes);
        var session = new MobileAccessSession
        {
            UserId = user.Id,
            TokenHash = Hash(token),
            CreatedAtUtc = DateTime.UtcNow,
            ExpiresAtUtc = expires,
            CreatedFromIp = ipAddress
        };
        _db.MobileAccessSessions.Add(session);
        await _db.SaveChangesAsync();
        return new IssuedMobileAccessToken(token, expires, session.Id);
    }

    public async Task RevokeAsync(Guid sessionId, string userId)
    {
        var session = await _db.MobileAccessSessions.SingleOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId);
        if (session is null || session.RevokedAtUtc.HasValue) return;
        session.RevokedAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync();
    }

    public async Task RevokeAllAsync(string userId, Guid? exceptSessionId = null)
    {
        var sessions = await _db.MobileAccessSessions
            .Where(s => s.UserId == userId && s.RevokedAtUtc == null && (!exceptSessionId.HasValue || s.Id != exceptSessionId.Value))
            .ToListAsync();
        var now = DateTime.UtcNow;
        foreach (var session in sessions) session.RevokedAtUtc = now;
        if (sessions.Count > 0) await _db.SaveChangesAsync();
    }

    internal static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
