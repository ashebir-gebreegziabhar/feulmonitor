using System.ComponentModel.DataAnnotations;
using GasStationSystem.Models;

namespace GasStationSystem.ViewModels;

public sealed class MobileUserEditViewModel
{
    public string? UserId { get; set; }

    [Required, StringLength(120)]
    [Display(Name = "Full name")]
    public string FullName { get; set; } = string.Empty;

    [Required, StringLength(64, MinimumLength = 3)]
    [RegularExpression(@"^[A-Za-z0-9._-]+$", ErrorMessage = "Use letters, numbers, dots, underscores, or hyphens for the username.")]
    public string Username { get; set; } = string.Empty;

    [Required, EmailAddress, StringLength(256)]
    public string Email { get; set; } = string.Empty;

    [Phone, StringLength(32)]
    [Display(Name = "Phone number")]
    public string? PhoneNumber { get; set; }

    [Required, Range(1, int.MaxValue)]
    [Display(Name = "Assigned station")]
    public int StationId { get; set; }

    [Required]
    [RegularExpression("^(Operator|StationManager)$", ErrorMessage = "Choose an approved mobile operational role.")]
    public string Role { get; set; } = GasStationSystem.Models.Roles.Operator;

    public bool IsActive { get; set; } = true;
    public List<string> Permissions { get; set; } = new();
    public string? NewPassword { get; set; }

    public List<MobilePermissionOption> PermissionOptions { get; set; } = new();
    public List<MobileStationOption> Stations { get; set; } = new();
    public List<MobileRoleOption> Roles { get; set; } = new();
    public bool IsEdit => !string.IsNullOrWhiteSpace(UserId);
}

public sealed record MobilePermissionOption(string Key, string Label);
public sealed record MobileStationOption(int Id, string Name);
public sealed record MobileRoleOption(string Name, string Label);

public sealed class MobileUserDashboardViewModel
{
    public int TotalUsers { get; set; }
    public int ActiveUsers { get; set; }
    public int InactiveUsers { get; set; }
    public List<MobileStationCount> UsersByStation { get; set; } = new();
    public List<MobileUserRow> Users { get; set; } = new();
}

public sealed record MobileStationCount(int StationId, string StationName, int UserCount);

public sealed class MobileUserRow
{
    public string UserId { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public int? StationId { get; set; }
    public string StationName { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public List<string> Permissions { get; set; } = new();
    public bool IsActive { get; set; }
    public DateTime? LastMobileLoginAtUtc { get; set; }
}

public sealed class MobilePasswordResetViewModel
{
    [Required] public string UserId { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    [Required, MinLength(8), DataType(DataType.Password)] public string NewPassword { get; set; } = string.Empty;
}
