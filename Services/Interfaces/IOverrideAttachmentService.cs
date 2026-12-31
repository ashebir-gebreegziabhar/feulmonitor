namespace GasStationSystem.Services.Interfaces;

public interface IOverrideAttachmentService
{
    IReadOnlyList<IFormFile> NonEmpty(IEnumerable<IFormFile>? uploads);

    /// <summary>Throws InvalidOperationException when the upload batch breaks the size/type/count rules.</summary>
    void Validate(IReadOnlyCollection<IFormFile> files);

    /// <summary>Stores files in App_Data/OverrideAttachments and adds their rows. Returns written paths.</summary>
    Task<List<string>> SaveAsync(int requestId, IReadOnlyCollection<IFormFile> uploads, string userId);

    void DeleteFiles(IEnumerable<string> paths);

    /// <summary>Resolves a stored attachment filename inside the private bucket; throws on traversal.</summary>
    string GetPath(string bucket, string fileName);
}
