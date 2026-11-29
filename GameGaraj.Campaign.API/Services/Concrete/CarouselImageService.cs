using Dapper;
using Microsoft.Data.SqlClient;
using System.Data;
using GameGaraj.Campaign.API.Models;
using GameGaraj.Campaign.API.Services.Abstract;

namespace GameGaraj.Campaign.API.Services.Concrete
{
    public class CarouselImageService : ICarouselImageService
    {
        private readonly string _connectionString;

        public CarouselImageService(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("SqlServer")!;
        }

        private IDbConnection CreateConnection() => new SqlConnection(_connectionString);

        public async Task<List<CarouselImage>> GetAllAsync()
        {
            const string query = @"
                SELECT Id, ImageUrl, Title, Subtitle, BadgeText, BackgroundColor, TargetUrl, ButtonText, ProductIds, DisplayOrder, CreatedTime
                FROM CarouselImages
                ORDER BY DisplayOrder ASC, CreatedTime DESC";
            using var connection = CreateConnection();
            var images = await connection.QueryAsync<CarouselImage>(query);
            return images.ToList();
        }

        public async Task<CarouselImage?> GetByIdAsync(int id)
        {
            const string query = @"
                SELECT Id, ImageUrl, Title, Subtitle, BadgeText, BackgroundColor, TargetUrl, ButtonText, ProductIds, DisplayOrder, CreatedTime
                FROM CarouselImages
                WHERE Id = @Id";
            using var connection = CreateConnection();
            return await connection.QuerySingleOrDefaultAsync<CarouselImage>(query, new { Id = id });
        }

        public async Task<bool> SaveAsync(CarouselImage image)
        {
            const string query = @"
                INSERT INTO CarouselImages (ImageUrl, Title, Subtitle, BadgeText, BackgroundColor, TargetUrl, ButtonText, ProductIds, DisplayOrder)
                VALUES (@ImageUrl, @Title, @Subtitle, @BadgeText, @BackgroundColor, @TargetUrl, @ButtonText, @ProductIds, @DisplayOrder)";
            using var connection = CreateConnection();
            var affectedRows = await connection.ExecuteAsync(query, new
            {
                ImageUrl = image.ImageUrl ?? string.Empty,
                Title = image.Title ?? string.Empty,
                Subtitle = image.Subtitle ?? string.Empty,
                BadgeText = image.BadgeText ?? string.Empty,
                BackgroundColor = string.IsNullOrWhiteSpace(image.BackgroundColor)
                    ? "linear-gradient(135deg, #1e1b4b 0%, #312e81 50%, #0f172a 100%)"
                    : image.BackgroundColor,
                TargetUrl = image.TargetUrl ?? string.Empty,
                ButtonText = string.IsNullOrWhiteSpace(image.ButtonText) ? "Keşfet" : image.ButtonText,
                ProductIds = image.ProductIds ?? string.Empty,
                image.DisplayOrder
            });
            return affectedRows > 0;
        }

        public async Task<bool> UpdateAsync(CarouselImage image)
        {
            const string query = @"
                UPDATE CarouselImages
                SET ImageUrl = @ImageUrl,
                    Title = @Title,
                    Subtitle = @Subtitle,
                    BadgeText = @BadgeText,
                    BackgroundColor = @BackgroundColor,
                    TargetUrl = @TargetUrl,
                    ButtonText = @ButtonText,
                    ProductIds = @ProductIds,
                    DisplayOrder = @DisplayOrder
                WHERE Id = @Id";
            using var connection = CreateConnection();
            var affectedRows = await connection.ExecuteAsync(query, new
            {
                image.Id,
                ImageUrl = image.ImageUrl ?? string.Empty,
                Title = image.Title ?? string.Empty,
                Subtitle = image.Subtitle ?? string.Empty,
                BadgeText = image.BadgeText ?? string.Empty,
                BackgroundColor = string.IsNullOrWhiteSpace(image.BackgroundColor)
                    ? "linear-gradient(135deg, #1e1b4b 0%, #312e81 50%, #0f172a 100%)"
                    : image.BackgroundColor,
                TargetUrl = image.TargetUrl ?? string.Empty,
                ButtonText = string.IsNullOrWhiteSpace(image.ButtonText) ? "Keşfet" : image.ButtonText,
                ProductIds = image.ProductIds ?? string.Empty,
                image.DisplayOrder
            });
            return affectedRows > 0;
        }

        public async Task<bool> DeleteAsync(int id)
        {
            const string query = "DELETE FROM CarouselImages WHERE Id = @Id";
            using var connection = CreateConnection();
            var affectedRows = await connection.ExecuteAsync(query, new { Id = id });
            return affectedRows > 0;
        }
    }
}
