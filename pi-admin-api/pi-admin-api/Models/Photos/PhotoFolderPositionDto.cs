namespace pi_admin_api.Models.Photos
{
    public class PhotoFolderPositionDto
    {
        public string RelativePath { get; set; } = string.Empty;
        public string FirstPhotoId { get; set; } = string.Empty;
        public int Position { get; set; }
        public int Page { get; set; }
        public int PageSize { get; set; }
        public int IndexInPage { get; set; }
        public int PhotoCount { get; set; }
    }
}