using System.ComponentModel.DataAnnotations;

namespace GasStationSystem.Models;

// A single global row (no StationId — the login page is pre-authentication, so it can't
// be station-scoped). Lets a Super Admin swap the login background image without any
// code change or redeploy — upload a new photo from Settings -> Login Page, and every
// future page load picks it up immediately.
public class LoginAppearanceSettings
{
    public int Id { get; set; }

    // Relative site URL (e.g. "/uploads/branding/login-bg-....jpg" or the shipped
    // default "/images/login-bg-default.jpg"). Can also be an absolute external URL.
    [MaxLength(500)]
    public string BackgroundImageUrl { get; set; } = "/images/login-bg-default.jpg";

    [MaxLength(150)]
    public string BrandTitle { get; set; } = "PetroCore";

    [MaxLength(150)]
    public string BrandSubtitle { get; set; } = "3-Day Refill Guard";

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public string? UpdatedByUserId { get; set; }
}
