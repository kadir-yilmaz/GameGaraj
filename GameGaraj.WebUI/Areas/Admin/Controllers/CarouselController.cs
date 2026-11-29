using GameGaraj.WebUI.Models.Campaigns;
using GameGaraj.WebUI.Services.Abstract;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace GameGaraj.WebUI.Areas.Admin.Controllers
{
    [Area("Admin")]
    [Authorize(Roles = "admin, editor")]
    public class CarouselController : Controller
    {
        private readonly ICampaignService _campaignService;
        private readonly IPhotoStockService _photoStockService;
        private readonly ICatalogService _catalogService;
        private readonly ILogger<CarouselController> _logger;

        public CarouselController(
            ICampaignService campaignService,
            IPhotoStockService photoStockService,
            ICatalogService catalogService,
            ILogger<CarouselController> logger)
        {
            _campaignService = campaignService;
            _photoStockService = photoStockService;
            _catalogService = catalogService;
            _logger = logger;
        }

        public async Task<IActionResult> Index()
        {
            var imagesTask = _campaignService.GetCarouselImagesAsync();
            var rulesTask = _campaignService.GetAllRulesAsync();
            var couponsTask = _campaignService.GetPublicCouponsAsync();
            var rewardsTask = _campaignService.GetAllRewardRulesAsync();
            await Task.WhenAll(imagesTask, rulesTask, couponsTask, rewardsTask);

            var images = await imagesTask ?? new List<CarouselImageViewModel>();
            var now = DateTime.UtcNow;
            var activeRules = (await rulesTask ?? new List<CampaignRuleViewModel>())
                .Where(r => r.IsActive && (!r.StartDate.HasValue || r.StartDate.Value <= now) && (!r.EndDate.HasValue || r.EndDate.Value.Date >= now.Date))
                .ToList();
            var publicCoupons = (await couponsTask ?? new List<CouponViewModel>())
                .Where(c => !c.IsUsed && (!c.ExpiryDate.HasValue || c.ExpiryDate.Value >= DateTime.Now))
                .ToList();
            var rewardRules = (await rewardsTask ?? new List<CouponRewardRuleViewModel>())
                .Where(rr => rr.IsActive)
                .ToList();

            ViewBag.ActiveRules = activeRules;
            ViewBag.PublicCoupons = publicCoupons;
            ViewBag.RewardRules = rewardRules;

            return View(images);
        }

        [HttpGet]
        public async Task<IActionResult> SearchProducts(string q)
        {
            if (string.IsNullOrWhiteSpace(q) || q.Length < 2)
                return Json(Array.Empty<object>());

            var products = await _catalogService.SearchProductsAsync(q);
            if (!products.Any())
            {
                var fallbackPage = await _catalogService.GetAdminProductsPageAsync(query: q, isActive: true, page: 1, pageSize: 15);
                products = fallbackPage.Items;
            }

            return Json(products.Take(10).Select(p => new
            {
                id = p.Id,
                name = p.Name,
                brand = p.Brand,
                price = p.Price,
                imageUrl = p.FirstImageUrl
            }));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(
            int id,
            IFormFile? photo,
            string? imageUrl,
            string? title,
            string? subtitle,
            string? badgeText,
            string? backgroundColor,
            string? targetUrl,
            string? buttonText,
            string? productIds,
            int displayOrder)
        {
            string finalImageUrl = string.Empty;

            if (photo != null && photo.Length > 0)
            {
                try
                {
                    var files = new FormFileCollection { photo };
                    var uploadedUrls = await _photoStockService.UploadPhotosAsync(files, "carousel", "bg");
                    if (uploadedUrls != null && uploadedUrls.Count > 0)
                    {
                        finalImageUrl = uploadedUrls[0];
                    }
                    else
                    {
                        TempData["Error"] = "Görsel yüklenemedi (PhotoStock API yanıt vermedi). Görselsiz renkli arka plan veya URL ile tekrar deneyebilirsiniz.";
                        return RedirectToAction(nameof(Index));
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Carousel image upload failed");
                    TempData["Error"] = $"Görsel yüklenirken hata oluştu: {ex.Message}";
                    return RedirectToAction(nameof(Index));
                }
            }
            else if (!string.IsNullOrWhiteSpace(imageUrl))
            {
                finalImageUrl = imageUrl.Trim();
            }

            if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(finalImageUrl))
            {
                TempData["Error"] = "Lütfen en azından bir Başlık veya Görsel ekleyin.";
                return RedirectToAction(nameof(Index));
            }

            var model = new CarouselImageViewModel
            {
                Id = id,
                ImageUrl = finalImageUrl,
                Title = title?.Trim() ?? string.Empty,
                Subtitle = subtitle?.Trim() ?? string.Empty,
                BadgeText = badgeText?.Trim() ?? string.Empty,
                BackgroundColor = string.IsNullOrWhiteSpace(backgroundColor)
                    ? "linear-gradient(135deg, #1e1b4b 0%, #312e81 50%, #0f172a 100%)"
                    : backgroundColor.Trim(),
                TargetUrl = targetUrl?.Trim() ?? string.Empty,
                ButtonText = string.IsNullOrWhiteSpace(buttonText) ? "Keşfet" : buttonText.Trim(),
                ProductIds = productIds?.Trim() ?? string.Empty,
                DisplayOrder = displayOrder,
                CreatedTime = DateTime.UtcNow
            };

            bool success;
            if (id > 0)
            {
                success = await _campaignService.UpdateCarouselImageAsync(model);
                TempData[success ? "Success" : "Error"] = success
                    ? $"Carousel slaytı (#{id}) başarıyla güncellendi."
                    : "Carousel slaytı güncellenemedi.";
            }
            else
            {
                success = await _campaignService.CreateCarouselImageAsync(model);
                TempData[success ? "Success" : "Error"] = success
                    ? "Carousel slaytı başarıyla eklendi."
                    : "Carousel slaytı veritabanına kaydedilemedi.";
            }

            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id, string? imageUrl)
        {
            if (id <= 0)
            {
                TempData["Error"] = "Geçersiz slayt ID'si.";
                return RedirectToAction(nameof(Index));
            }

            var success = await _campaignService.DeleteCarouselImageAsync(id);
            if (success)
            {
                TempData["Success"] = "Carousel slaytı başarıyla silindi.";

                if (!string.IsNullOrWhiteSpace(imageUrl) && imageUrl.Contains("/photos/", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        await _photoStockService.DeletePhotoAsync(imageUrl);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "PhotoStock delete failed for: {Url}", imageUrl);
                    }
                }
            }
            else
            {
                TempData["Error"] = "Carousel slaytı silinemedi.";
            }

            return RedirectToAction(nameof(Index));
        }
    }
}
