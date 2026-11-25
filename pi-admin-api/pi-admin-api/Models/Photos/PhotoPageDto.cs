namespace pi_admin_api.Models.Photos;

public class PhotoPageDto
{
    public List<PhotoDto> Photos { get; set; } = new();

    public int Page { get; set; }

    public int PageSize { get; set; }

    public int TotalCount { get; set; }

    public bool HasMore { get; set; }
}