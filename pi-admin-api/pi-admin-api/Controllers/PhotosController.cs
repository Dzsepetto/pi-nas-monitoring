using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using pi_admin_api.Services.Interfaces;
using pi_admin_api.Models.Photos;

namespace PiAdminApi.Controllers;

[ApiController]
[Authorize]
[Route("api/photos")]
public class PhotosController : ControllerBase
{
    private readonly IPhotoService _photoService;

    public PhotosController(IPhotoService photoService)
    {
        _photoService = photoService;
    }

    [HttpGet]
    public ActionResult<PhotoPageDto> GetPhotos(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 100)
    {
        return Ok(_photoService.GetPhotos(page, pageSize));
    }

    [HttpGet("{id}")]
    public ActionResult<PhotoDto> GetPhoto(string id)
    {
        var photo = _photoService.GetPhoto(id);

        if (photo is null)
            return NotFound();

        return Ok(photo);
    }

    [HttpGet("{id}/original")]
    public IActionResult GetOriginal(string id)
    {
        var photo = _photoService.GetPhoto(id);

        if (photo is null)
            return NotFound();

        var stream = _photoService.OpenPhoto(id);

        if (stream is null)
            return NotFound();

        return File(
            stream,
            photo.ContentType,
            enableRangeProcessing: true
        );
    }

    [HttpGet("{id}/download")]
    public IActionResult DownloadPhoto(string id)
    {
        var photo = _photoService.GetPhoto(id);

        if (photo is null)
            return NotFound();

        var stream = _photoService.OpenPhoto(id);

        if (stream is null)
            return NotFound();

        return File(
            stream,
            photo.ContentType,
            photo.FileName,
            enableRangeProcessing: true
        );
    }
}