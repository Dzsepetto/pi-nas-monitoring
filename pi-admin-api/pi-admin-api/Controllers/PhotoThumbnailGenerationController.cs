using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using pi_admin_api.Services.Interfaces;

namespace pi_admin_api.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/photos/thumbnails")]
    public class PhotoThumbnailGenerationController : ControllerBase
    {
        private readonly IPhotoThumbnailGenerationService _generationService;

        public PhotoThumbnailGenerationController(IPhotoThumbnailGenerationService generationService)
        {
            _generationService = generationService;
        }

        [HttpPost("start")]
        public IActionResult Start([FromQuery] int? limit = null)
        {
            if (limit.HasValue && limit.Value <= 0)
            {
                return BadRequest(new
                {
                    message = "Limit must be greater than zero."
                });
            }

            if (!_generationService.Start(limit))
            {
                return Conflict(new
                {
                    message = "Thumbnail generation cannot be started."
                });
            }

            return Accepted(new
            {
                message = "Thumbnail generation started."
            });
        }

        [HttpGet("status")]
        public IActionResult GetStatus()
        {
            return Ok(_generationService.GetStatus());
        }

        [HttpPost("cancel")]
        public IActionResult Cancel()
        {
            if (!_generationService.Cancel())
            {
                return Conflict(new
                {
                    message = "Thumbnail generation is not running."
                });
            }

            return Accepted(new
            {
                message = "Thumbnail generation cancellation requested."
            });
        }
    }
}