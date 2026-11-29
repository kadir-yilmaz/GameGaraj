using System.ComponentModel.DataAnnotations;

namespace GameGaraj.WebUI.Models.Campaigns
{
    public class CarouselImageViewModel
    {
        public int Id { get; set; }

        [Display(Name = "Görsel URL (Opsiyonel)")]
        public string ImageUrl { get; set; } = string.Empty;

        [Display(Name = "Başlık")]
        public string Title { get; set; } = string.Empty;

        [Display(Name = "Alt Başlık")]
        public string Subtitle { get; set; } = string.Empty;

        [Display(Name = "Rozet (Badge)")]
        public string BadgeText { get; set; } = string.Empty;

        [Display(Name = "Arka Plan Rengi / Gradient")]
        public string BackgroundColor { get; set; } = "linear-gradient(135deg, #1e1b4b 0%, #312e81 50%, #0f172a 100%)";

        [Display(Name = "Tıklanınca Gidilecek URL")]
        public string TargetUrl { get; set; } = string.Empty;

        [Display(Name = "Buton Metni")]
        public string ButtonText { get; set; } = "Keşfet";

        [Display(Name = "Yanda Gösterilecek Ürün ID'leri")]
        public string ProductIds { get; set; } = string.Empty;

        [Display(Name = "Görüntüleme Sırası")]
        public int DisplayOrder { get; set; }

        public DateTime CreatedTime { get; set; }

        public List<string> ParsedProductIds =>
            string.IsNullOrWhiteSpace(ProductIds)
                ? new List<string>()
                : ProductIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                            .Distinct()
                            .Take(2)
                            .ToList();
    }
}
