using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace pi_admin_api.Controllers
{
    [ApiController]
    [AllowAnonymous]
    [Route("api/version")]
    public class VersionController : ControllerBase
    {
        [HttpGet]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public IActionResult GetVersion()
        {
            var assembly = typeof(VersionController).Assembly;
            var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
            var buildId = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(x => x.Key == "BuildId")?.Value ?? "unknown";

            return Ok(new
            {
                version = version.Split('+')[0],
                buildId
            });
        }
    }
}