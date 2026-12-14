namespace pi_admin_api.Models.Photos
{
    public class PhotoFolderPageDto
    {
        public string RelativePath { get; set; } = string.Empty;

        public string? ParentPath { get; set; }

        public int DirectPhotoCount { get; set; }

        public List<PhotoFolderDto> Folders { get; set; } = new();
    }
}