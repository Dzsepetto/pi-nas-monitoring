using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using pi_admin_api.Models;
using pi_admin_api.Models.Configuration;
using pi_admin_api.Services.Interfaces;

namespace pi_admin_api.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/config")]
    public class NasConfigController : ControllerBase
    {
        private readonly INasConfigService _nasConfigService;
        private readonly IPhotoOperationGuard _operationGuard;
        private readonly ILogger<NasConfigController> _logger;

        public NasConfigController(INasConfigService nasConfigService, IPhotoOperationGuard operationGuard, ILogger<NasConfigController> logger)
        {
            _nasConfigService = nasConfigService;
            _operationGuard = operationGuard;
            _logger = logger;
        }

        [HttpGet]
        public ActionResult<ApiResponse<NasConfig>> GetConfig()
        {
            return Ok(ApiResponse<NasConfig>.Ok(_nasConfigService.GetConfig()));
        }

        [HttpPost("reload")]
        public ActionResult<ApiResponse<NasConfig>> Reload()
        {
            using var operationLease = _operationGuard.TryAcquire("ConfigReload");

            if (operationLease == null)
                return Conflict(ApiResponse<NasConfig>.Fail("PHOTO_OPERATION_RUNNING", "Another photo operation is already running."));

            try
            {
                _nasConfigService.Reload();

                return Ok(ApiResponse<NasConfig>.Ok(_nasConfigService.GetConfig()));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "NAS configuration reload failed.");

                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponse<NasConfig>.Fail("CONFIG_RELOAD_FAILED", "NAS configuration reload failed. Check the server logs for details."));
            }
        }
    }
}