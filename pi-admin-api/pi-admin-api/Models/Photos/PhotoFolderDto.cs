namespace pi_admin_api.Models.Photos
{
    public class PhotoFolderDto
    {
        public string Name { get; set; } = string.Empty;

        public string RelativePath { get; set; } = string.Empty;

        public int PhotoCount { get; set; }

        public int DirectPhotoCount { get; set; }

        public bool HasSubfolders { get; set; }
    }
}