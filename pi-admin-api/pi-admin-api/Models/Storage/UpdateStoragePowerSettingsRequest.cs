using System.ComponentModel.DataAnnotations;

namespace pi_admin_api.Models.Storage;

public sealed class UpdateStoragePowerSettingsRequest
{
    [Required]
    public int? IdleTimeoutSeconds { get; set; }
}