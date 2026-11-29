namespace GameGaraj.Campaign.API.Models
{
    /// <summary>
    /// Anasayfa Hero Carousel özel slayt modeli (renkli arka plan, başlık, hedef URL ve ürün kartları).
    /// </summary>
    public class CarouselImage
    {
        public int Id { get; set; }
        public string ImageUrl { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Subtitle { get; set; } = string.Empty;
        public string BadgeText { get; set; } = string.Empty;
        public string BackgroundColor { get; set; } = "linear-gradient(135deg, #1e1b4b 0%, #312e81 50%, #0f172a 100%)";
        public string TargetUrl { get; set; } = string.Empty;
        public string ButtonText { get; set; } = "Keşfet";
        public string ProductIds { get; set; } = string.Empty;
        public int DisplayOrder { get; set; }
        public DateTime CreatedTime { get; set; } = DateTime.UtcNow;
    }
}
