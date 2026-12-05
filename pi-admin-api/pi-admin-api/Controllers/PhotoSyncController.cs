using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using pi_admin_api.Models;
using pi_admin_api.Models.Photos;
using pi_admin_api.Services.Interfaces;

namespace pi_admin_api.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/photos/sync")]
    public class PhotoSyncController : ControllerBase
    {
        private readonly IPhotoSyncService _syncService;
        private readonly IPhotoOperationGuard _operationGuard;

        public PhotoSyncController(IPhotoSyncService syncService, IPhotoOperationGuard operationGuard)
        {
            _syncService = syncService;
            _operationGuard = operationGuard;
        }

        [HttpPost("quick")]
        public IActionResult StartQuick()
        {
            return StartSync(PhotoSyncMode.Quick);
        }

        [HttpPost("full")]
        public IActionResult StartFull()
        {
            return StartSync(PhotoSyncMode.Full);
        }

        [HttpGet("status")]
        public ActionResult<ApiResponse<PhotoSyncStatus>> GetStatus()
        {
            return Ok(ApiResponse<PhotoSyncStatus>.Ok(_syncService.GetStatus()));
        }

        [HttpPost("cancel")]
        public IActionResult Cancel()
        {
            if (!_syncService.Cancel())
                return Conflict(ApiResponse<string>.Fail("SYNC_NOT_RUNNING", "Photo synchronization is not running."));

            return Accepted(ApiResponse<string>.Ok("Photo synchronization cancellation requested."));
        }

        private IActionResult StartSync(PhotoSyncMode mode)
        {
            if (!_syncService.Start(mode))
            {
                var operation = _operationGuard.GetCurrentOperation();
                var message = operation == null ? "Photo synchronization cannot be started." : $"Another photo operation is already running: {operation}.";

                return Conflict(ApiResponse<string>.Fail("SYNC_START_FAILED", message));
            }

            return Accepted(ApiResponse<string>.Ok($"{mode} synchronization started."));
        }
    }
}