using GameGaraj.WebUI.Services.Concrete;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GameGaraj.WebUI.Areas.Admin.Controllers
{
    [Area("Admin")]
    [Authorize(Roles = "admin")]
    public class DbCenterAdminController : Controller
    {
        private readonly DbCenterService _dbCenterService;

        public DbCenterAdminController(DbCenterService dbCenterService)
        {
            _dbCenterService = dbCenterService;
        }

        public async Task<IActionResult> Index(CancellationToken ct)
        {
            var model = await _dbCenterService.GetStatusAsync(ct);
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Switch(string targetCenter, CancellationToken ct)
        {
            var (success, message) = await _dbCenterService.SwitchCenterAsync(targetCenter, ct);
            TempData[success ? "DbCenterSuccess" : "DbCenterError"] = message;
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ApplyTargets(Dictionary<string, string> targets, CancellationToken ct)
        {
            var (success, message) = await _dbCenterService.ApplyServiceTargetsAsync(targets ?? new(), ct);
            TempData[success ? "DbCenterSuccess" : "DbCenterError"] = message;
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Backup(string serviceKey, string sourceCenter = "kadirserver", CancellationToken ct = default)
        {
            var (success, message) = await _dbCenterService.BackupToS3Async(serviceKey, sourceCenter, ct);
            TempData[success ? "DbCenterSuccess" : "DbCenterError"] = message;
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> BackupAll(string sourceCenter = "kadirserver", CancellationToken ct = default)
        {
            var (success, message) = await _dbCenterService.BackupAllToS3Async(sourceCenter, ct);
            TempData[success ? "DbCenterSuccess" : "DbCenterError"] = message;
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Restore(string key, string targetCenter = "aws", CancellationToken ct = default)
        {
            var (success, message) = await _dbCenterService.RestoreFromS3Async(key, targetCenter, ct);
            TempData[success ? "DbCenterSuccess" : "DbCenterError"] = message;
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteBackup(string key, CancellationToken ct)
        {
            var (success, message) = await _dbCenterService.DeleteS3BackupAsync(key, ct);
            TempData[success ? "DbCenterSuccess" : "DbCenterError"] = message;
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        public async Task<IActionResult> CompareMedia(CancellationToken ct)
        {
            var diff = await _dbCenterService.CompareMinioAndS3Async(ct);
            return Json(diff);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult StartMediaSync([FromForm] string direction = "minio-to-s3")
        {
            var (started, message) = _dbCenterService.StartMediaSync(direction);
            return Json(new { started, message, progress = _dbCenterService.GetMediaSyncProgress() });
        }

        [HttpGet]
        public IActionResult MediaSyncStatus()
        {
            return Json(_dbCenterService.GetMediaSyncProgress());
        }
    }
}
