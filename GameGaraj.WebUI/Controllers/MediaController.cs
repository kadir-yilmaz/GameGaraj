using GameGaraj.WebUI.Services.Concrete;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GameGaraj.WebUI.Controllers
{
    [AllowAnonymous]
    public class MediaController : Controller
    {
        private readonly DbCenterService _dbCenterService;

        public MediaController(DbCenterService dbCenterService)
        {
            _dbCenterService = dbCenterService;
        }

        [HttpGet("/media/{**key}")]
        public async Task<IActionResult> Get(string key, CancellationToken ct)
        {
            Response.Headers.CacheControl = "no-store";

            if (string.IsNullOrWhiteSpace(key))
                return NotFound();

            var opened = await _dbCenterService.OpenMediaStreamAsync(key, ct);
            if (opened == null)
                return NotFound();

            var (stream, contentType, owner) = opened.Value;
            HttpContext.Response.RegisterForDispose(owner);
            Response.Headers.CacheControl = "public, max-age=86400";
            return File(stream, contentType);
        }
    }
}
