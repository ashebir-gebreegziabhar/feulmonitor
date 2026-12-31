using System.ComponentModel.DataAnnotations;

namespace GasStationSystem.ViewModels;

// Roles that Super Admin may assign to station-scoped operational/controller accounts.
public enum StationAdminRole { StationOperator = 0, TradeOfficeController = 1 }

public class AdminListRow
{
    public string UserId { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public string RoleLabel { get; set; } = string.Empty;
    public string? PrimaryStationName { get; set; }
    public List<string> AdditionalStationNames { get; set; } = new();
    public bool IsActive { get; set; }
}

public class CreateAdminViewModel
{
    [Required, MaxLength(150)]
    [Display(Name = "Full Name")]
    public string FullName { get; set; } = string.Empty;

    [Required, EmailAddress]
    public string Email { get; set; } = string.Empty;

    [Phone]
    [Display(Name = "Phone Number")]
    public string? PhoneNumber { get; set; }

    [Required, MaxLength(50)]
    public string Username { get; set; } = string.Empty;

    [Required, DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;

    [Required]
    public StationAdminRole Role { get; set; } = StationAdminRole.StationOperator;

    [Required(ErrorMessage = "Select the administrator's primary station.")]
    [Display(Name = "Primary Station")]
    public int? PrimaryStationId { get; set; }

    [Display(Name = "Additional Stations")]
    public List<int> AdditionalStationIds { get; set; } = new();

    public List<StationOption> Stations { get; set; } = new();
}

public class EditAdminViewModel
{
    public string UserId { get; set; } = string.Empty;

    [Required, MaxLength(150)]
    [Display(Name = "Full Name")]
    public string FullName { get; set; } = string.Empty;

    [Required, EmailAddress]
    public string Email { get; set; } = string.Empty;

    [Phone]
    [Display(Name = "Phone Number")]
    public string? PhoneNumber { get; set; }

    [Required]
    public StationAdminRole Role { get; set; }

    [Required(ErrorMessage = "Select the administrator's primary station.")]
    [Display(Name = "Primary Station")]
    public int? PrimaryStationId { get; set; }

    [Display(Name = "Additional Stations")]
    public List<int> AdditionalStationIds { get; set; } = new();

    public bool IsActive { get; set; }

    public List<StationOption> Stations { get; set; } = new();
}

public class ResetPasswordViewModel
{
    public string UserId { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;

    [Required, DataType(DataType.Password)]
    [Display(Name = "New Password")]
    public string NewPassword { get; set; } = string.Empty;
}

public class CreateTradeOfficeControllerViewModel
{
    [Required, MaxLength(150)] public string FullName { get; set; } = string.Empty;
    [Required, EmailAddress] public string Email { get; set; } = string.Empty;
    [Required, MaxLength(50)] public string Username { get; set; } = string.Empty;
    [Required, DataType(DataType.Password)] public string Password { get; set; } = string.Empty;
    [Phone] public string? PhoneNumber { get; set; }
    [Required(ErrorMessage = "Assign at least one station for approval scope.")] public int? PrimaryStationId { get; set; }
    public List<StationOption> Stations { get; set; } = new();
}
