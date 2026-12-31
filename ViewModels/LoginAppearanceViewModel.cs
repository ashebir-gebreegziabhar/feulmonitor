using System.ComponentModel.DataAnnotations;

namespace GasStationSystem.ViewModels;

public class LoginAppearanceViewModel
{
    [Display(Name = "Background Image URL")]
    public string BackgroundImageUrl { get; set; } = string.Empty;

    [Display(Name = "Or Upload a New Image")]
    public IFormFile? BackgroundImageFile { get; set; }

    [Required, MaxLength(150)]
    [Display(Name = "Brand Title")]
    public string BrandTitle { get; set; } = "PetroCore";

    [Required, MaxLength(150)]
    [Display(Name = "Brand Subtitle")]
    public string BrandSubtitle { get; set; } = "3-Day Refill Guard";
}
