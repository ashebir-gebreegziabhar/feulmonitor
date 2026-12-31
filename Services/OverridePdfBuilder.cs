using System.Text.Json;
using GasStationSystem.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace GasStationSystem.Services;

/// <summary>Single renderer for stamped override request/authorization PDFs.</summary>
public static class OverridePdfBuilder
{
    public static async Task<byte[]> BuildAsync(OverrideRequest r, StampDocumentLayout? layout, string? stampUrl,
        string title, string status, string stationName, string requesterName, string? reviewerName,
        string? secondaryStampUrl, string webRootPath)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        byte[]? stamp = await ReadAssetAsync(webRootPath, stampUrl);
        byte[]? secondaryStamp = await ReadAssetAsync(webRootPath, secondaryStampUrl);
        if (title == "Override Authorization" && (stamp is null || secondaryStamp is null))
            throw new InvalidOperationException("Both the Trade Office and originating station stamp images must be available to generate an authorization document.");
        var paper = layout?.PaperSize == "A5" ? PageSizes.A5 : PageSizes.A4;
        var document = Document.Create(container => container.Page(page =>
        {
            page.Size(paper); page.Margin(34.0157f);
            page.DefaultTextStyle(style => style.FontFamily("Inter", "Lato").FontSize(layout?.PaperSize == "A5" ? 10.5f : 11f));
            if (stamp is not null && secondaryStamp is not null)
                page.Header().PaddingBottom(14).Row(row =>
                {
                    row.RelativeItem().AlignCenter().Height((float)((layout?.HeightMm ?? 22m) * 2.83465m)).Image(stamp).FitArea();
                    row.RelativeItem().AlignCenter().Height((float)((layout?.HeightMm ?? 22m) * 2.83465m)).Image(secondaryStamp).FitArea();
                });
            else if (stamp is not null && layout is not null && (layout.Placement is "Top" or "Both"))
                page.Header().Column(slot => { slot.Item().PaddingTop((float)(layout.MarginTopMm * 2.83465m)).PaddingLeft((float)(layout.MarginLeftMm * 2.83465m)).PaddingRight((float)(layout.MarginRightMm * 2.83465m)).AlignCenter().Width((float)(layout.WidthMm * 2.83465m)).Height((float)(layout.HeightMm * 2.83465m)).Image(stamp).FitArea(); slot.Item().Height((float)(layout.SpacingMm * 2.83465m)); });
            if (stamp is not null && secondaryStamp is null && layout is not null && (layout.Placement is "Bottom" or "Both"))
                page.Footer().Column(slot => { slot.Item().Height((float)(layout.SpacingMm * 2.83465m)); slot.Item().PaddingLeft((float)(layout.MarginLeftMm * 2.83465m)).PaddingRight((float)(layout.MarginRightMm * 2.83465m)).PaddingBottom((float)(layout.MarginBottomMm * 2.83465m)).AlignCenter().Width((float)(layout.WidthMm * 2.83465m)).Height((float)(layout.HeightMm * 2.83465m)).Image(stamp).FitArea(); });
            page.Content().Column(col =>
            {
                col.Item().Text(title).FontSize(20).Bold();
                col.Item().Text($"Request reference: {r.RequestReferenceNumber}").Bold();
                if (!string.IsNullOrWhiteSpace(r.ApprovalReferenceNumber)) col.Item().Text($"Decision reference: {r.ApprovalReferenceNumber}").Bold();
                if (title == "Override Request") col.Item().Text("Originating station stamp only — not evidence of Trade Office approval.").Italic();
                col.Item().Text($"Status: {status}"); col.Item().Text($"Submitted: {(r.SubmittedAt ?? r.RequestedAt):yyyy-MM-dd HH:mm} UTC");
                col.Item().Text($"Station: {stationName}"); col.Item().Text($"Vehicle: {r.Vehicle?.PlateNumber}");
                col.Item().Text($"Category: {r.Vehicle?.VehicleCategory?.Name}"); col.Item().Text($"Fuel: {r.Vehicle?.FuelType?.Name}; requested quantity: {r.RequestedQuantity}");
                col.Item().Text($"Last refill: {r.LastRefillDate:yyyy-MM-dd HH:mm} UTC");
                col.Item().Text($"Restriction window: {r.RestrictionStartedAt:yyyy-MM-dd HH:mm} – {r.RestrictionEndsAt:yyyy-MM-dd HH:mm} UTC");
                col.Item().Text($"Requested release: {(r.RequestedReleaseAt ?? r.RequestedAt):yyyy-MM-dd HH:mm} UTC");
                col.Item().Text($"Override reason: {r.Reason}");
                col.Item().Text($"Detailed justification: {r.DetailedJustification}");
                if (r.ReviewedAt.HasValue) { col.Item().Text($"Decision: {r.Status} at {r.ReviewedAt:yyyy-MM-dd HH:mm} UTC"); col.Item().Text($"Responding officer: {reviewerName}"); col.Item().Text($"Decision comments: {r.ReviewNotes}"); }
                col.Item().PaddingTop(18).Text($"Requesting operator: {requesterName}    Signature: __________________    Date: ______________");
                if (r.ReviewedAt.HasValue) col.Item().PaddingTop(12).Text("Trade Office authorized signature: ________________________    Date: ______________");
            });
        }));
        return document.GeneratePdf();
    }

    public static async Task<byte[]?> ReadAssetAsync(string webRootPath, string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var path = WebRootAssetPath(webRootPath, url);
        return path is not null && File.Exists(path) ? await File.ReadAllBytesAsync(path) : null;
    }

    public static string? WebRootAssetPath(string webRootPath, string url)
    {
        var root = Path.GetFullPath(webRootPath);
        var relative = url.Trim().Replace('\\', '/').TrimStart('/', '~').Replace('/', Path.DirectorySeparatorChar);
        var path = Path.GetFullPath(Path.Combine(root, relative));
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return path.StartsWith(prefix, comparison) ? path : null;
    }

    public static string NormalizePaperSize(string? value) =>
        string.Equals(value, "A5", StringComparison.OrdinalIgnoreCase) ? "A5" : "A4";

    public static List<StampDocumentLayout> DeserializeLayouts(string? json)
    {
        try
        {
            var rows = string.IsNullOrWhiteSpace(json) ? new() : JsonSerializer.Deserialize<List<StampDocumentLayout>>(json) ?? new();
            foreach (var row in rows) row.Alignment = "Center";
            return rows;
        }
        catch (JsonException) { return new(); }
    }

    public static StampDocumentLayout? LegacyLayout(int? width, int? left, int? top, string documentType, string paper) =>
        width.HasValue
            ? new StampDocumentLayout
            {
                DocumentType = documentType, PaperSize = paper, Placement = top <= 40 ? "Top" : "Bottom",
                Alignment = "Center", WidthMm = Math.Clamp(width.Value * 0.2646m, 10m, paper == "A4" ? 186m : 124m), HeightMm = 22
            }
            : null;
}
