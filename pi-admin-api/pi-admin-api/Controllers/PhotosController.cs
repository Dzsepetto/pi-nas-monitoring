using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using pi_admin_api.Services.Interfaces;

namespace pi_admin_api.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/photos")]
    public class PhotosController : ControllerBase
    {
        private readonly IPhotoService _photoService;
        private readonly IPhotoPreviewService _previewService;

        private readonly IPhotoThumbnailService _thumbnailService;

        public PhotosController(IPhotoService photoService, IPhotoThumbnailService thumbnailService, IPhotoPreviewService previewService)
        {
            _photoService = photoService;
            _thumbnailService = thumbnailService;
            _previewService = previewService;
        }

        [HttpGet]
        public IActionResult GetPhotos(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 100)
        {
            return Ok(_photoService.GetPhotos(page, pageSize));
        }

        [HttpGet("{id}")]
        public IActionResult GetPhoto(string id)
        {
            var photo = _photoService.GetPhoto(id);

            if (photo == null)
            {
                return NotFound();
            }

            return Ok(photo);
        }

        [HttpGet("{id}/thumbnail")]
        public async Task<IActionResult> GetThumbnail(
            string id,
            CancellationToken cancellationToken)
        {
            var path = await _thumbnailService.GetThumbnailAsync(id, cancellationToken);

            if (path == null)
            {
                return NotFound();
            }

            Response.Headers.CacheControl =
                "private, no-cache";

            return PhysicalFile(
                path,
                "image/jpeg");
        }

        [HttpGet("{id}/original")]
        public IActionResult GetOriginal(string id)
        {
            var photo = _photoService.GetPhoto(id);

            if (photo == null)
            {
                return NotFound();
            }

            var stream = _photoService.OpenPhoto(id);

            if (stream == null)
            {
                return NotFound();
            }

            return File(
                stream,
                photo.ContentType,
                enableRangeProcessing: true);
        }
        [HttpGet("{id}/preview")]
        public async Task<IActionResult> GetPreview(string id, CancellationToken cancellationToken)
        {
            var previewPath = await _previewService.GetPreviewAsync(id, cancellationToken);

            if (previewPath == null)
            {
                return NotFound();
            }

            return PhysicalFile(previewPath, "image/jpeg", enableRangeProcessing: true);
        }

        [HttpGet("{id}/download")]
        public IActionResult DownloadPhoto(string id)
        {
            var photo = _photoService.GetPhoto(id);

            if (photo == null)
            {
                return NotFound();
            }

            var stream = _photoService.OpenPhoto(id);

            if (stream == null)
            {
                return NotFound();
            }

            return File(
                stream,
                photo.ContentType,
                photo.FileName,
                enableRangeProcessing: true);
        }
    }
}