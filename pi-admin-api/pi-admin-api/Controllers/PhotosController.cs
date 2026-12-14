using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using pi_admin_api.Models;
using pi_admin_api.Models.Photos;
using pi_admin_api.Services.Interfaces;

namespace pi_admin_api.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/photos")]
    public class PhotosController : ControllerBase
    {
        private readonly IPhotoService _photoService;
        private readonly IPhotoThumbnailService _thumbnailService;
        private readonly IPhotoPreviewService _previewService;

        public PhotosController(IPhotoService photoService, IPhotoThumbnailService thumbnailService, IPhotoPreviewService previewService)
        {
            _photoService = photoService;
            _thumbnailService = thumbnailService;
            _previewService = previewService;
        }

        [HttpGet]
        public ActionResult<ApiResponse<PhotoPageDto>> GetPhotos([FromQuery] int page = 1, [FromQuery] int pageSize = 100)
        {
            var result = _photoService.GetPhotos(page, pageSize);

            return Ok(ApiResponse<PhotoPageDto>.Ok(result));
        }

        [HttpGet("{id}")]
        public ActionResult<ApiResponse<PhotoDto>> GetPhoto(string id)
        {
            var result = _photoService.GetPhoto(id);

            if (result is null)
                return NotFound();

            return Ok(ApiResponse<PhotoDto>.Ok(result));
        }

        [HttpGet("folders")]
        public ActionResult<ApiResponse<PhotoFolderPageDto>> GetFolders([FromQuery] string? path = null)
        {
            var relativePath = path ?? string.Empty;

            if (relativePath.StartsWith('/') || relativePath.Contains('\\') || relativePath.Contains(':') || relativePath.Contains('\0'))
                return BadRequest(ApiResponse<PhotoFolderPageDto>.Fail("INVALID_FOLDER_PATH", "Invalid folder path."));

            if (relativePath.Length > 0 && relativePath.Split('/').Any(segment => string.IsNullOrWhiteSpace(segment) || segment == "." || segment == ".."))
                return BadRequest(ApiResponse<PhotoFolderPageDto>.Fail("INVALID_FOLDER_PATH", "Invalid folder path."));

            var result = _photoService.GetFolders(relativePath);

            return Ok(ApiResponse<PhotoFolderPageDto>.Ok(result));
        }
        [HttpGet("position")]
        public ActionResult<ApiResponse<PhotoFolderPositionDto>> GetFolderPosition([FromQuery] string? path = null, [FromQuery] int pageSize = 100)
        {
            var relativePath = path ?? string.Empty;

            if (relativePath.StartsWith('/') || relativePath.Contains('\\') || relativePath.Contains(':') || relativePath.Contains('\0'))
                return BadRequest(ApiResponse<PhotoFolderPositionDto>.Fail("INVALID_FOLDER_PATH", "Invalid folder path."));

            if (relativePath.Length > 0 && relativePath.Split('/').Any(segment => string.IsNullOrWhiteSpace(segment) || segment == "." || segment == ".."))
                return BadRequest(ApiResponse<PhotoFolderPositionDto>.Fail("INVALID_FOLDER_PATH", "Invalid folder path."));

            var result = _photoService.GetFolderPosition(relativePath, pageSize);

            if (result is null)
                return NotFound(ApiResponse<PhotoFolderPositionDto>.Fail("FOLDER_NOT_FOUND", "The folder does not contain any photos."));

            return Ok(ApiResponse<PhotoFolderPositionDto>.Ok(result));
        }

        [HttpGet("{id}/thumbnail")]
        public async Task<IActionResult> GetThumbnail(string id, CancellationToken cancellationToken)
        {
            var stream = await _thumbnailService.OpenThumbnailAsync(id, cancellationToken);

            if (stream is null)
                return NotFound();

            Response.Headers.CacheControl = "private, no-cache";

            return File(stream, "image/jpeg");
        }

        [HttpGet("{id}/original")]
        public async Task<IActionResult> GetOriginal(string id, CancellationToken cancellationToken)
        {
            var photo = _photoService.GetPhoto(id);

            if (photo is null)
                return NotFound();

            var stream = await _photoService.OpenPhotoAsync(id, cancellationToken);

            if (stream is null)
                return NotFound();

            return File(stream, photo.ContentType, enableRangeProcessing: true);
        }

        [HttpGet("{id}/preview")]
        public async Task<IActionResult> GetPreview(string id, CancellationToken cancellationToken)
        {
            var stream = await _previewService.OpenPreviewAsync(id, cancellationToken);

            if (stream is null)
                return NotFound();

            return File(stream, "image/jpeg", enableRangeProcessing: true);
        }

        [HttpGet("{id}/download")]
        public async Task<IActionResult> DownloadPhoto(string id, CancellationToken cancellationToken)
        {
            var photo = _photoService.GetPhoto(id);

            if (photo is null)
                return NotFound();

            var stream = await _photoService.OpenPhotoAsync(id, cancellationToken);

            if (stream is null)
                return NotFound();

            return File(stream, photo.ContentType, photo.FileName, enableRangeProcessing: true);
        }
    }
}