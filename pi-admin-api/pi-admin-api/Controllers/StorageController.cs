
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using pi_admin_api.Models;
using pi_admin_api.Models.HDSentinel;
using pi_admin_api.Models.Storage;
using pi_admin_api.Services;

namespace pi_admin_api.Controllers;

[ApiController]
[Authorize]
[Route("api/storage")]
public sealed class StorageController : ControllerBase
{
    private readonly StorageSummaryService _summaryService;
    private readonly StorageDetailService _detailService;
    private readonly DiskDiagnosticsCache _diagnosticsCache;

    public StorageController(StorageSummaryService summaryService, StorageDetailService detailService, DiskDiagnosticsCache diagnosticsCache)
    {
        _summaryService = summaryService;
        _detailService = detailService;
        _diagnosticsCache = diagnosticsCache;
    }

    [HttpGet("summary")]
    public async Task<ActionResult<ApiResponse<List<StorageSummaryDto>>>> GetSummary(CancellationToken cancellationToken)
    {
        var result = await _summaryService.GetSummaryAsync(cancellationToken);

        return Ok(ApiResponse<List<StorageSummaryDto>>.Ok(result));
    }

    [HttpGet]
    public async Task<ActionResult<ApiResponse<List<StorageDetailDto>>>> GetAll(CancellationToken cancellationToken)
    {
        var result = await _detailService.GetAllAsync(cancellationToken);

        return Ok(ApiResponse<List<StorageDetailDto>>.Ok(result));
    }

    [HttpGet("{uuid}")]
    public async Task<ActionResult<ApiResponse<StorageDetailDto>>> GetByUuid(string uuid, CancellationToken cancellationToken)
    {
        var result = await _detailService.GetByUuidAsync(uuid, cancellationToken);

        if (result is null)
            return NotFound();

        return Ok(ApiResponse<StorageDetailDto>.Ok(result));
    }

    [HttpGet("diagnostics")]
    public ActionResult<ApiResponse<DiskDiagnosticsSnapshot>> GetDiagnostics()
    {
        return Ok(ApiResponse<DiskDiagnosticsSnapshot>.Ok(_diagnosticsCache.GetSnapshot()));
    }

    [HttpPost("diagnostics/refresh")]
    public async Task<ActionResult<ApiResponse<DiskDiagnosticsSnapshot>>> RefreshDiagnostics([FromQuery] bool force = false, CancellationToken cancellationToken = default)
    {
        var result = force
            ? await _diagnosticsCache.RefreshAsync(cancellationToken)
            : await _diagnosticsCache.RefreshIfStaleAsync(cancellationToken);

        return Ok(ApiResponse<DiskDiagnosticsSnapshot>.Ok(result));
    }
}
