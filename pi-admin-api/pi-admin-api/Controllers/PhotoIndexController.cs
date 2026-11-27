using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using pi_admin_api.Services.Interfaces;

namespace pi_admin_api.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/photos/index")]
    public class PhotoIndexController : ControllerBase
    {
        private readonly IPhotoIndexService _indexService;

        public PhotoIndexController(
            IPhotoIndexService indexService)
        {
            _indexService = indexService;
        }

        [HttpPost("start")]
        public IActionResult Start()
        {
            if (!_indexService.Start())
            {
                return Conflict(new
                {
                    message =
                        "Photo indexing cannot be started."
                });
            }

            return Accepted(new
            {
                message = "Photo indexing started."
            });
        }

        [HttpGet("status")]
        public IActionResult GetStatus()
        {
            return Ok(_indexService.GetStatus());
        }

        [HttpPost("cancel")]
        public IActionResult Cancel()
        {
            if (!_indexService.Cancel())
            {
                return Conflict(new
                {
                    message =
                        "Photo indexing is not running."
                });
            }

            return Accepted(new
            {
                message =
                    "Photo indexing cancellation requested."
            });
        }
    }
}