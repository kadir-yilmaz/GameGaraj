namespace GameGaraj.WebUI.Models.Products
{
    public class ProductUpdateInput
    {
        private string? _brand;
        private string? _slug;
        private string? _description;
        private string? _coverImageKey;

        [System.ComponentModel.DataAnnotations.Required(ErrorMessage = "Ürün kimliği bulunamadı.")]
        public string Id { get; set; } = string.Empty;
        [System.ComponentModel.DataAnnotations.Required(ErrorMessage = "Ürün adı zorunludur.")]
        public string Name { get; set; } = string.Empty;

        [System.ComponentModel.DataAnnotations.Required(ErrorMessage = "Marka zorunludur.")]
        public string? Brand
        {
            get => _brand ?? string.Empty;
            set => _brand = value;
        }

        public string? Slug
        {
            get => _slug ?? string.Empty;
            set => _slug = value;
        }

        [System.ComponentModel.DataAnnotations.Range(typeof(decimal), "0", "999999999", ErrorMessage = "Fiyat sıfır veya daha büyük olmalıdır.")]
        public decimal Price { get; set; }
        [System.ComponentModel.DataAnnotations.Range(0, int.MaxValue, ErrorMessage = "Stok sıfır veya daha büyük olmalıdır.")]
        public int Stock { get; set; }
        public bool IsActive { get; set; } = true;
        public bool IsFeatured { get; set; }

        public string? Description
        {
            get => _description ?? string.Empty;
            set => _description = value;
        }

        [System.ComponentModel.DataAnnotations.Required(ErrorMessage = "Kategori seçmelisiniz.")]
        public string CategoryId { get; set; } = string.Empty;
        public List<string> ImageUrls { get; set; } = new();

        public string? CoverImageKey
        {
            get => _coverImageKey ?? string.Empty;
            set => _coverImageKey = value;
        }
        public List<string> ImageOrder { get; set; } = new();
        public IFormFileCollection? Photos { get; set; }
        public Dictionary<string, string> Specs { get; set; } = new();
    }
}
