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

        [HttpGet("{id}/thumbnail")]
        public async Task<IActionResult> GetThumbnail(string id, CancellationToken cancellationToken)
        {
            var path = await _thumbnailService.GetThumbnailAsync(id, cancellationToken);

            if (path is null)
                return NotFound();

            Response.Headers.CacheControl = "private, no-cache";

            return PhysicalFile(path, "image/jpeg");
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
            var previewPath = await _previewService.GetPreviewAsync(id, cancellationToken);

            if (previewPath is null)
                return NotFound();

            return PhysicalFile(previewPath, "image/jpeg", enableRangeProcessing: true);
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