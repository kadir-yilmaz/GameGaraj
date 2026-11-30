using GameGaraj.WebUI.Models.Baskets;
using GameGaraj.WebUI.Models.Common;
using GameGaraj.WebUI.Models.Products;
using GameGaraj.WebUI.Services.Abstract;
using GameGaraj.WebUI.Settings;
using Microsoft.Extensions.Options;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace GameGaraj.WebUI.Services.Concrete
{
    public class CatalogService : ICatalogService
    {
        private readonly HttpClient _httpClient;
        private readonly ILogger<CatalogService> _logger;
        private readonly ServiceApiSettings _settings; // Added
        private readonly DbCenterService _dbCenterService;

        public CatalogService(HttpClient httpClient, ILogger<CatalogService> logger, IOptions<ServiceApiSettings> settings, DbCenterService dbCenterService) // Modified constructor
        {
            _httpClient = httpClient;
            _logger = logger;
            _settings = settings.Value; // Initialized settings
            _dbCenterService = dbCenterService;
        }

        private static string NormalizeSearchText(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;

            var normalized = value.Trim().ToLower(new CultureInfo("tr-TR")).Normalize(NormalizationForm.FormD);
            var builder = new StringBuilder(normalized.Length);

            foreach (var c in normalized)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                {
                    builder.Append(c);
                }
            }

            return builder.ToString()
                .Replace('ı', 'i')
                .Replace('ğ', 'g')
                .Replace('ü', 'u')
                .Replace('ş', 's')
                .Replace('ö', 'o')
                .Replace('ç', 'c');
        }

        private static int GetEditDistance(string left, string right)
        {
            if (left == right) return 0;
            if (left.Length == 0) return right.Length;
            if (right.Length == 0) return left.Length;

            var costs = new int[right.Length + 1];
            for (var j = 0; j <= right.Length; j++) costs[j] = j;

            for (var i = 1; i <= left.Length; i++)
            {
                var previous = costs[0];
                costs[0] = i;

                for (var j = 1; j <= right.Length; j++)
                {
                    var current = costs[j];
                    costs[j] = left[i - 1] == right[j - 1]
                        ? previous
                        : Math.Min(Math.Min(costs[j] + 1, costs[j - 1] + 1), previous + 1);
                    previous = current;
                }
            }

            return costs[right.Length];
        }

        private static int GetSearchScore(string text, string keyword)
        {
            var normalizedText = NormalizeSearchText(text);
            var normalizedKeyword = NormalizeSearchText(keyword);
            if (string.IsNullOrWhiteSpace(normalizedText) || string.IsNullOrWhiteSpace(normalizedKeyword)) return int.MaxValue;

            if (normalizedText == normalizedKeyword) return 0;
            if (normalizedText.StartsWith(normalizedKeyword)) return 1;
            if (normalizedText.Contains(normalizedKeyword)) return 2;

            var distance = GetEditDistance(normalizedText, normalizedKeyword);
            var allowedDistance = normalizedKeyword.Length <= 5 ? 1 : 2;
            return distance <= allowedDistance ? 10 + distance : int.MaxValue;
        }

        private void SetProductImageUrls(List<ProductViewModel>? products)
        {
            if (products == null || !products.Any()) return;
            foreach (var product in products)
            {
                SetProductImageUrls(product);
            }
        }

        private void SetProductImageUrls(ProductViewModel? product)
        {
            if (product?.ImageUrls == null || !product.ImageUrls.Any()) return;

            for (int i = 0; i < product.ImageUrls.Count; i++)
            {
                // Never expose a direct MinIO URL to the browser. The WebUI proxy chooses
                // MinIO or S3 when each image request arrives, including after failover.
                if (Uri.TryCreate(product.ImageUrls[i], UriKind.Absolute, out var imageUri) &&
                    imageUri.Host.Contains("minio", StringComparison.OrdinalIgnoreCase))
                {
                    var objectPath = imageUri.AbsolutePath;
                    var bucketMarker = "/gamegaraj/";
                    var bucketIndex = objectPath.IndexOf(bucketMarker, StringComparison.OrdinalIgnoreCase);
                    var key = bucketIndex >= 0
                        ? objectPath[(bucketIndex + bucketMarker.Length)..]
                        : objectPath.TrimStart('/');
                    product.ImageUrls[i] = "/media/" + Uri.UnescapeDataString(key);
                    continue;
                }

                if (!product.ImageUrls[i].StartsWith("http", StringComparison.OrdinalIgnoreCase) &&
                    !product.ImageUrls[i].StartsWith("/media/", StringComparison.OrdinalIgnoreCase))
                {
                    var key = product.ImageUrls[i].TrimStart('/');
                    const string legacyBucketPrefix = "gamegaraj/";
                    if (key.StartsWith(legacyBucketPrefix, StringComparison.OrdinalIgnoreCase))
                        key = key[legacyBucketPrefix.Length..];
                    product.ImageUrls[i] = "/media/" + key;
                }
            }
        }

        public async Task<List<ProductViewModel>> GetAllProductsAsync(string? categoryId = null, string? sortBy = null, decimal? minPrice = null, decimal? maxPrice = null, Dictionary<string, string[]>? specs = null, string? brand = null)
        {
            try
            {
                // Build query parameters
                var queryBuilder = new StringBuilder("products");
                var queryParams = new List<string>();

                if (!string.IsNullOrEmpty(categoryId))
                    queryParams.Add($"categoryId={Uri.EscapeDataString(categoryId)}");

                if (!string.IsNullOrEmpty(sortBy))
                    queryParams.Add($"sortBy={sortBy}");

                if (minPrice.HasValue)
                    queryParams.Add($"minPrice={minPrice}");

                if (maxPrice.HasValue)
                    queryParams.Add($"maxPrice={maxPrice}");

                if (!string.IsNullOrWhiteSpace(brand))
                    queryParams.Add($"brand={Uri.EscapeDataString(brand)}");

                if (specs != null && specs.Any())
                {
                    var reservedSpecKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                    {
                        "category", "categoryId", "sortBy", "minPrice", "maxPrice", "search", "brand"
                    };

                    foreach (var spec in specs)
                    {
                        if (reservedSpecKeys.Contains(spec.Key)) continue;

                        if (spec.Value != null && spec.Value.Length > 0)
                        {
                            var values = string.Join(",", spec.Value.Where(v => !string.IsNullOrEmpty(v)));
                            if (!string.IsNullOrEmpty(values))
                            {
                                queryParams.Add($"specs[{spec.Key}]={Uri.EscapeDataString(values)}");
                            }
                        }
                    }
                }

                if (queryParams.Any())
                    queryBuilder.Append("?").Append(string.Join("&", queryParams));

                var requestUri = queryBuilder.ToString();

                var response = await _httpClient.GetAsync(requestUri);

                if (!response.IsSuccessStatusCode)
                {
                    using (_logger.BeginScope(new Dictionary<string, object?>
                    {
                        ["LogType"] = "BusinessRequest",
                        ["RequestArea"] = "WebUI",
                        ["Operation"] = "ProductList"
                    }))
                    {
                        _logger.LogWarning(
                            "Product list failed from Catalog API. StatusCode={StatusCode}, CategoryId={CategoryId}, Brand={Brand}",
                            (int)response.StatusCode,
                            categoryId,
                            brand);
                    }

                    return new List<ProductViewModel>();
                }

                var content = await response.Content.ReadAsStringAsync();

                var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                List<ProductViewModel>? products = null;

                // Robust Deserialization: Handle both raw arrays and wrapped objects (value: [])
                if (!string.IsNullOrWhiteSpace(content))
                {
                    if (content.TrimStart().StartsWith("{"))
                    {
                        using var doc = JsonDocument.Parse(content);
                        if (doc.RootElement.TryGetProperty("value", out var valueProp))
                        {
                            products = JsonSerializer.Deserialize<List<ProductViewModel>>(valueProp.GetRawText(), options);
                        }
                    }

                    if (products == null)
                    {
                        products = JsonSerializer.Deserialize<List<ProductViewModel>>(content, options);
                    }
                }

                var result = products ?? new List<ProductViewModel>();
                SetProductImageUrls(result);
                return result;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[CatalogService] Error fetching products");
                return new List<ProductViewModel>();
            }
        }

        public async Task<PagedResultViewModel<ProductViewModel>> GetAdminProductsPageAsync(string? query = null, string? categoryId = null, bool? isFeatured = null, bool? isActive = null, string? stockState = null, int page = 1, int pageSize = 20)
        {
            try
            {
                var queryParams = new List<string>
                {
                    $"page={page}",
                    $"pageSize={pageSize}"
                };

                if (!string.IsNullOrWhiteSpace(query))
                    queryParams.Add($"q={Uri.EscapeDataString(query)}");

                if (!string.IsNullOrWhiteSpace(categoryId))
                    queryParams.Add($"categoryId={Uri.EscapeDataString(categoryId)}");

                if (isFeatured.HasValue)
                    queryParams.Add($"isFeatured={isFeatured.Value.ToString().ToLowerInvariant()}");

                if (isActive.HasValue)
                    queryParams.Add($"isActive={isActive.Value.ToString().ToLowerInvariant()}");

                if (!string.IsNullOrWhiteSpace(stockState))
                    queryParams.Add($"stockState={Uri.EscapeDataString(stockState)}");

                var response = await _httpClient.GetAsync($"products/admin?{string.Join("&", queryParams)}");
                if (!response.IsSuccessStatusCode)
                    return new PagedResultViewModel<ProductViewModel> { Page = page, PageSize = pageSize };

                var content = await response.Content.ReadAsStringAsync();
                var result = JsonSerializer.Deserialize<PagedResultViewModel<ProductViewModel>>(content, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                }) ?? new PagedResultViewModel<ProductViewModel> { Page = page, PageSize = pageSize };

                SetProductImageUrls(result.Items);
                return result;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[CatalogService] Error fetching admin products page");
                return new PagedResultViewModel<ProductViewModel> { Page = page, PageSize = pageSize };
            }
        }

        public async Task<List<ProductViewModel>> SearchProductsAsync(string keyword)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(keyword)) return new List<ProductViewModel>();

                using var searchScope = _logger.BeginScope(new Dictionary<string, object?>
                {
                    ["LogType"] = "BusinessRequest",
                    ["RequestArea"] = "WebUI",
                    ["Operation"] = "ProductSearch",
                    ["SearchTerm"] = keyword,
                    ["Page"] = 1
                });

                _logger.LogInformation(
                    "Product search requested from WebUI. Event={Event}, SearchTerm={SearchTerm}, Page={Page}",
                    "ProductSearchSubmitted",
                    keyword,
                    1);

                var response = await _httpClient.GetAsync($"products/search?q={Uri.EscapeDataString(keyword)}");

                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning(
                        "Product search failed from Catalog API. Event={Event}, StatusCode={StatusCode}, SearchTerm={SearchTerm}",
                        "ProductSearchFailed",
                        (int)response.StatusCode,
                        keyword);

                    return new List<ProductViewModel>();
                }

                var content = await response.Content.ReadAsStringAsync();
                var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                List<ProductViewModel>? products = null;

                if (!string.IsNullOrWhiteSpace(content))
                {
                    if (content.TrimStart().StartsWith("{"))
                    {
                        using var doc = JsonDocument.Parse(content);
                        if (doc.RootElement.TryGetProperty("value", out var valueProp))
                        {
                            products = JsonSerializer.Deserialize<List<ProductViewModel>>(valueProp.GetRawText(), options);
                        }
                    }

                    if (products == null)
                    {
                        products = JsonSerializer.Deserialize<List<ProductViewModel>>(content, options);
                    }
                }

                var result = products ?? new List<ProductViewModel>();
                SetProductImageUrls(result);

                _logger.LogInformation(
                    "Product search result rendered by WebUI. Event={Event}, SearchTerm={SearchTerm}, ResultCount={ResultCount}",
                    "ProductSearchResultRendered",
                    keyword,
                    result.Count);

                return result;
            }
            catch (Exception ex)
            {
                using (_logger.BeginScope(new Dictionary<string, object?>
                {
                    ["LogType"] = "BusinessRequest",
                    ["RequestArea"] = "WebUI",
                    ["Operation"] = "ProductSearch",
                    ["SearchTerm"] = keyword,
                    ["Page"] = 1
                }))
                {
                    _logger.LogError(
                        ex,
                        "Product search failed from WebUI. Event={Event}, SearchTerm={SearchTerm}, Page={Page}",
                        "ProductSearchFailed",
                        keyword,
                        1);
                }

                return new List<ProductViewModel>();
            }
        }
        public async Task<List<ProductViewModel>> GetFeaturedProductsAsync()
        {
            try
            {
                var response = await _httpClient.GetAsync("products/featured");

                if (!response.IsSuccessStatusCode)
                    return new List<ProductViewModel>();

                var content = await response.Content.ReadAsStringAsync();
                var products = JsonSerializer.Deserialize<List<ProductViewModel>>(content, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                var result = products ?? new List<ProductViewModel>();
                SetProductImageUrls(result);
                return result;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[CatalogService] Error fetching featured products");
                return new List<ProductViewModel>();
            }
        }

        public async Task<ProductViewModel?> GetProductByIdAsync(string id)
        {
            var response = await _httpClient.GetAsync($"products/{id}");

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning($"[CatalogService] GetProductByIdAsync failed with status {response.StatusCode} for ID {id}");
                return null;
            }

            var content = await response.Content.ReadAsStringAsync();
            try
            {
                var product = JsonSerializer.Deserialize<ProductViewModel>(content, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                SetProductImageUrls(product);
                return product;
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, $"[CatalogService] GetProductByIdAsync failed to deserialize response for ID '{id}'. Content: '{content}'");
                throw;
            }
        }

        public async Task<ProductViewModel?> GetProductBySlugAsync(string slug)
        {
            var response = await _httpClient.GetAsync($"products/slug/{slug}");

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning($"[CatalogService] GetProductBySlugAsync failed with status {response.StatusCode} for slug {slug}");
                return null;
            }

            var content = await response.Content.ReadAsStringAsync();
            try
            {
                var product = JsonSerializer.Deserialize<ProductViewModel>(content, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                SetProductImageUrls(product);
                return product;
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, $"[CatalogService] GetProductBySlugAsync failed to deserialize response for slug '{slug}'. Content: '{content}'");
                throw;
            }
        }

        public async Task<List<CategoryViewModel>> GetAllCategoriesAsync()
        {
            try
            {
                var response = await _httpClient.GetAsync("categories");

                if (!response.IsSuccessStatusCode)
                    return new List<CategoryViewModel>();

                var content = await response.Content.ReadAsStringAsync();
                var categories = JsonSerializer.Deserialize<List<CategoryViewModel>>(content, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                return categories ?? new List<CategoryViewModel>();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[CatalogService] Error fetching categories");
                return new List<CategoryViewModel>();
            }
        }

        public async Task<List<CategoryViewModel>> SearchCategoriesAsync(string keyword)
        {
            var rootCategories = await GetAllCategoriesAsync();
            if (string.IsNullOrWhiteSpace(keyword)) return new List<CategoryViewModel>();

            var allCategories = new List<CategoryViewModel>();
            
            void FlattenCategories(IEnumerable<CategoryViewModel> source)
            {
                foreach (var item in source)
                {
                    allCategories.Add(item);
                    if (item.Children != null && item.Children.Any())
                    {
                        FlattenCategories(item.Children);
                    }
                }
            }
            
            FlattenCategories(rootCategories);

            return allCategories
                .Select(c => new { Category = c, Score = GetSearchScore(c.Name, keyword) })
                .Where(x => x.Score < int.MaxValue)
                .OrderBy(x => x.Score)
                .ThenBy(x => x.Category.Name)
                .Select(x => x.Category)
                .ToList();
        }

        public async Task<List<string>> SearchBrandsAsync(string keyword)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(keyword)) return new List<string>();

                var response = await _httpClient.GetAsync($"products/brands?q={Uri.EscapeDataString(keyword)}");
                if (!response.IsSuccessStatusCode) return new List<string>();

                var content = await response.Content.ReadAsStringAsync();
                var brands = System.Text.Json.JsonSerializer.Deserialize<List<string>>(content, new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                return brands ?? new List<string>();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[CatalogService] Error fetching brands");
                return new List<string>();
            }
        }

        public async Task<List<SearchSuggestionViewModel>> SearchSuggestionsAsync(string keyword)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(keyword)) return new List<SearchSuggestionViewModel>();

                var response = await _httpClient.GetAsync($"products/search/suggestions?q={Uri.EscapeDataString(keyword)}");
                if (!response.IsSuccessStatusCode) return new List<SearchSuggestionViewModel>();

                var content = await response.Content.ReadAsStringAsync();
                var suggestions = JsonSerializer.Deserialize<List<SearchSuggestionViewModel>>(content, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                }) ?? new List<SearchSuggestionViewModel>();

                foreach (var suggestion in suggestions.Where(x => string.Equals(x.Type, "product", StringComparison.OrdinalIgnoreCase)))
                {
                    if (string.IsNullOrWhiteSpace(suggestion.ImageUrl))
                    {
                        suggestion.ImageUrl = ProductViewModel.DefaultImageUrl;
                    }
                    else if (!suggestion.ImageUrl.StartsWith("http") && !suggestion.ImageUrl.StartsWith("/"))
                    {
                        var imageBaseUrl = _dbCenterService.GetEffectivePhotoBaseUrl(_settings.PhotoBaseUrl);

                        suggestion.ImageUrl = $"{imageBaseUrl.TrimEnd('/')}/{suggestion.ImageUrl.TrimStart('/')}";
                    }
                    else if (Uri.TryCreate(suggestion.ImageUrl, UriKind.Absolute, out var suggestionImageUri) &&
                             suggestionImageUri.Host.Contains("minio", StringComparison.OrdinalIgnoreCase))
                    {
                        var path = suggestionImageUri.AbsolutePath;
                        var marker = "/gamegaraj/";
                        var markerIndex = path.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
                        var key = markerIndex >= 0 ? path[(markerIndex + marker.Length)..] : path.TrimStart('/');
                        suggestion.ImageUrl = "/media/" + Uri.UnescapeDataString(key);
                    }
                    else if (!suggestion.ImageUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase) &&
                             !suggestion.ImageUrl.StartsWith("/media/", StringComparison.OrdinalIgnoreCase))
                    {
                        var key = suggestion.ImageUrl.TrimStart('/');
                        const string legacyBucketPrefix = "gamegaraj/";
                        if (key.StartsWith(legacyBucketPrefix, StringComparison.OrdinalIgnoreCase))
                            key = key[legacyBucketPrefix.Length..];
                        suggestion.ImageUrl = "/media/" + key;
                    }
                }

                return suggestions;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[CatalogService] Error fetching search suggestions");
                return new List<SearchSuggestionViewModel>();
            }
        }

        public async Task<SearchIndexStatusViewModel?> GetSearchIndexStatusAsync()
        {
            try
            {
                var response = await _httpClient.GetAsync("products/search/status");
                if (!response.IsSuccessStatusCode) return null;

                var content = await response.Content.ReadAsStringAsync();
                return JsonSerializer.Deserialize<SearchIndexStatusViewModel>(content, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[CatalogService] Error fetching search index status");
                return null;
            }
        }

        public async Task<ReindexResultViewModel?> ReindexSearchIndexAsync()
        {
            try
            {
                var response = await _httpClient.PostAsync("products/search/reindex", null);
                if (!response.IsSuccessStatusCode) return null;

                var content = await response.Content.ReadAsStringAsync();
                return JsonSerializer.Deserialize<ReindexResultViewModel>(content, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[CatalogService] Error rebuilding search index");
                return null;
            }
        }

        public async Task<SearchIndexDocumentPageViewModel> GetSearchIndexDocumentPreviewsAsync(int page = 1, int pageSize = 100)
        {
            try
            {
                var response = await _httpClient.GetAsync($"products/search/documents?page={page}&pageSize={pageSize}");
                if (!response.IsSuccessStatusCode) return new SearchIndexDocumentPageViewModel();

                var content = await response.Content.ReadAsStringAsync();
                return JsonSerializer.Deserialize<SearchIndexDocumentPageViewModel>(content, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                }) ?? new SearchIndexDocumentPageViewModel();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[CatalogService] Error fetching search index document previews");
                return new SearchIndexDocumentPageViewModel();
            }
        }

        public async Task<List<ProductViewModel>> GetProductsByCategoryAsync(string categoryId)
        {
            var response = await _httpClient.GetAsync($"products/category/{categoryId}");

            if (!response.IsSuccessStatusCode)
                return new List<ProductViewModel>();

            var content = await response.Content.ReadAsStringAsync();
            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            List<ProductViewModel>? products = null;

            if (!string.IsNullOrWhiteSpace(content))
            {
                if (content.TrimStart().StartsWith("{"))
                {
                    using var doc = JsonDocument.Parse(content);
                    if (doc.RootElement.TryGetProperty("value", out var valueProp))
                    {
                        products = JsonSerializer.Deserialize<List<ProductViewModel>>(valueProp.GetRawText(), options);
                    }
                }

                if (products == null)
                {
                    products = JsonSerializer.Deserialize<List<ProductViewModel>>(content, options);
                }
            }

            var result = products ?? new List<ProductViewModel>();
            SetProductImageUrls(result);
            return result;
        }
        public async Task<CategoryViewModel?> CreateCategoryAsync(CategoryCreateInput model)
        {
            var response = await _httpClient.PostAsJsonAsync("categories", model);

            if (!response.IsSuccessStatusCode)
                return null;

            var content = await response.Content.ReadAsStringAsync();
            var category = JsonSerializer.Deserialize<CategoryViewModel>(content, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });

            return category;
        }

        public async Task<CategoryViewModel?> UpdateCategoryAsync(string id, CategoryCreateInput model)
        {
            var response = await _httpClient.PutAsJsonAsync($"categories/{id}", model);

            if (!response.IsSuccessStatusCode)
                return null;

            var content = await response.Content.ReadAsStringAsync();
            var category = JsonSerializer.Deserialize<CategoryViewModel>(content, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });

            return category;
        }

        public async Task<bool> ToggleCategoryShowOnHomeAsync(string id)
        {
            var response = await _httpClient.PutAsync($"categories/{id}/toggle-show-on-home", null);
            return response.IsSuccessStatusCode;
        }

        public async Task<bool> DeleteCategoryAsync(string id)
        {
            var response = await _httpClient.DeleteAsync($"categories/{id}");
            return response.IsSuccessStatusCode;
        }

        public async Task<bool> AddAttributeAsync(string categoryId, CategoryAttributeInput model)
        {
            var response = await _httpClient.PostAsJsonAsync($"categories/{categoryId}/attributes", model);
            return response.IsSuccessStatusCode;
        }

        public async Task<bool> UpdateAttributeAsync(string categoryId, string attributeId, CategoryAttributeInput model)
        {
            var response = await _httpClient.PutAsJsonAsync($"categories/{categoryId}/attributes/{attributeId}", model);
            return response.IsSuccessStatusCode;
        }

        public async Task<bool> DeleteAttributeAsync(string categoryId, string attributeId)
        {
            var response = await _httpClient.DeleteAsync($"categories/{categoryId}/attributes/{attributeId}");
            return response.IsSuccessStatusCode;
        }

        public async Task<CategoryViewModel?> GetCategoryByIdAsync(string id)
        {
            var response = await _httpClient.GetAsync($"categories/{id}");

            if (!response.IsSuccessStatusCode)
                return null;

            var content = await response.Content.ReadAsStringAsync();
            var category = JsonSerializer.Deserialize<CategoryViewModel>(content, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });

            return category;
        }

        public async Task<CategoryViewModel?> GetCategoryBySlugAsync(string slug)
        {
            var response = await _httpClient.GetAsync($"categories/slug/{slug}");

            if (!response.IsSuccessStatusCode)
                return null;

            var content = await response.Content.ReadAsStringAsync();
            var category = JsonSerializer.Deserialize<CategoryViewModel>(content, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });

            return category;
        }

        public async Task<ProductViewModel?> CreateProductAsync(ProductCreateInput model)
        {
            // Send only the Catalog API contract. ProductCreateInput also contains
            // browser upload fields (IFormFileCollection, CoverImageKey, ImageOrder)
            // which are not part of the API DTO.
            var payload = new
            {
                model.Name,
                model.Brand,
                model.Description,
                model.Price,
                model.Stock,
                model.IsActive,
                model.IsFeatured,
                model.ImageUrls,
                model.CategoryId,
                model.Specs
            };

            try
            {
                using var response = await _httpClient.PostAsJsonAsync("products", payload);
                var content = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogError(
                        "Catalog API product creation failed. StatusCode={StatusCode}, Response={Response}",
                        (int)response.StatusCode,
                        content);
                    return null;
                }

                return JsonSerializer.Deserialize<ProductViewModel>(content, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Catalog API product creation request failed");
                return null;
            }
        }

        public async Task<bool> UpdateProductAsync(ProductUpdateInput model)
        {
            var response = await _httpClient.PutAsJsonAsync("products", model);
            return response.IsSuccessStatusCode;
        }

        public async Task<bool> DeleteProductAsync(string id)
        {
            var response = await _httpClient.DeleteAsync($"products/{id}");
            return response.IsSuccessStatusCode;
        }

        public async Task<GameGaraj.Shared.Dtos.StockValidationResponse?> ValidateStockAsync(GameGaraj.Shared.Dtos.StockValidationRequest request)
        {
            try
            {
                var response = await _httpClient.PostAsJsonAsync("products/stock/validate", request);
                var content = await response.Content.ReadAsStringAsync();

                if (string.IsNullOrWhiteSpace(content))
                    return null;

                var result = JsonSerializer.Deserialize<GameGaraj.Shared.Dtos.StockValidationResponse>(content, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                return result;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[CatalogService] Error validating stock before payment.");
                return new GameGaraj.Shared.Dtos.StockValidationResponse
                {
                    IsValid = false,
                    Errors = new List<string> { "Stok dogrulama servisine erisilemedi: " + ex.Message }
                };
            }
        }
    }
}
