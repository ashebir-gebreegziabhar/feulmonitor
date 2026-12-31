namespace GasStationSystem.Services.Interfaces;

public interface IOverrideDocumentService
{
    /// <summary>
    /// Returns the path of the approved override's authorization PDF, generating it on first use.
    /// Both the Trade Office stamp and the originating station stamp must be available.
    /// </summary>
    Task<string> EnsureAuthorizationDocumentAsync(int requestId, string actorUserId);

    /// <summary>Stamped PDF of the request itself (station stamp only).</summary>
    Task<byte[]> BuildRequestDocumentAsync(int requestId, string? paperSize);
}
