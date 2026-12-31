using System.ComponentModel.DataAnnotations;

namespace GasStationSystem.Models;

// Supports assigning a Station Administrator/Assistant Admin to MORE than one station.
// ApplicationUser.StationId remains the user's "primary" station (used as the default
// selection in forms and kept for backward compatibility); this table holds any
// additional stations granted to the same account. A user's full visible-station set
// is: primary StationId (if set) + every row here for that UserId.
public class AdminStationAssignment
{
    public int Id { get; set; }

    [Required]
    public string UserId { get; set; } = string.Empty;
    public ApplicationUser? User { get; set; }

    public int StationId { get; set; }
    public Station? Station { get; set; }

    public DateTime AssignedAt { get; set; } = DateTime.UtcNow;

    public string? AssignedByUserId { get; set; }
}
