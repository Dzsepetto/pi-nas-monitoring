using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using pi_admin_api.Models;
using pi_admin_api.Models.Photos;
using pi_admin_api.Services.Interfaces;

namespace pi_admin_api.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/photos/cache")]
    public class PhotoCacheCleanupController : ControllerBase
    {
        private readonly IPhotoCacheCleanupService _cacheCleanupService;
        private readonly IPhotoOperationGuard _operationGuard;
        private readonly ILogger<PhotoCacheCleanupController> _logger;

        public PhotoCacheCleanupController(IPhotoCacheCleanupService cacheCleanupService, IPhotoOperationGuard operationGuard, ILogger<PhotoCacheCleanupController> logger)
        {
            _cacheCleanupService = cacheCleanupService;
            _operationGuard = operationGuard;
            _logger = logger;
        }

        [HttpPost("scan")]
        public async Task<IActionResult> Scan(CancellationToken cancellationToken)
        {
            var operation = _operationGuard.GetCurrentOperation();

            if (operation != null)
                return Conflict(ApiResponse<PhotoCacheCleanupResult>.Fail("PHOTO_OPERATION_RUNNING", $"Another photo operation is already running: {operation}."));

            try
            {
                var result = await _cacheCleanupService.ScanAsync(cancellationToken);

                return Ok(ApiResponse<PhotoCacheCleanupResult>.Ok(result));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (InvalidOperationException ex) when (ex.Message == "Another photo operation is already running.")
            {
                return Conflict(ApiResponse<PhotoCacheCleanupResult>.Fail("PHOTO_OPERATION_RUNNING", ex.Message));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Photo cache scan failed.");

                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponse<PhotoCacheCleanupResult>.Fail("CACHE_SCAN_FAILED", "Photo cache scan failed. Check the server logs for details."));
            }
        }
    }
}