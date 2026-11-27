namespace pi_admin_api.Models.Photos;

public class PhotoOptions
{
    public string RootPath { get; set; } = string.Empty;
    public string DatabasePath { get; set; } = string.Empty;
    public string CachePath { get; set; } = string.Empty;
}