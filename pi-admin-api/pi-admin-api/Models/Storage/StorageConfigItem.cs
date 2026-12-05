namespace pi_admin_api.Models.Storage;

public sealed class StorageConfigItem
{
    public string DisplayName { get; set; } = string.Empty;
    public bool Visible { get; set; } = true;
    public int SortOrder { get; set; } = 0;
}