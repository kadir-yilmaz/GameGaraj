using GameGaraj.Shared.Observability;
using GameGaraj.Shared.Observability.Metrics;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Amazon;
using Amazon.S3;
using Minio;
using GameGaraj.PhotoStock.API.Services;

var builder = WebApplication.CreateBuilder(args);

// Elasticsearch Logging (tek sabit index: gamegaraj-photostock-api-logs)
builder.AddSimpleElasticLogging("photostock-api");

// OpenTelemetry (Tracing + Metrics)
builder.AddPrometheusMetrics("photostock-api");

// Custom Business Metrics
builder.Services.AddSingleton<PhotoStockMetrics>();

// Add services to the container.
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var useLocalStorage = builder.Configuration.GetValue<bool>("Minio:UseLocalStorage");
var minioEndpoint = builder.Configuration["Minio:Endpoint"];

if (useLocalStorage)
{
    builder.Services.AddScoped<IStorageService, LocalStorageService>();
}
else
{
    if (string.IsNullOrWhiteSpace(minioEndpoint))
    {
        throw new InvalidOperationException("Minio endpoint is required unless Minio:UseLocalStorage is true.");
    }

    builder.Services.AddScoped<IMinioClient>(sp =>
    {
        var endpoint = builder.Configuration["Minio:Endpoint"] ?? string.Empty;
        var accessKey = builder.Configuration["Minio:AccessKey"] ?? string.Empty;
        var secretKey = builder.Configuration["Minio:SecretKey"] ?? string.Empty;
        var secure = bool.TryParse(builder.Configuration["Minio:Secure"], out bool sec) && sec;

        if (string.IsNullOrWhiteSpace(accessKey) || string.IsNullOrWhiteSpace(secretKey))
        {
            throw new InvalidOperationException("Minio credentials are required.");
        }

        if (Uri.TryCreate(endpoint, UriKind.Absolute, out var endpointUri))
        {
            secure = endpointUri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
            endpoint = endpointUri.IsDefaultPort
                ? endpointUri.Host
                : $"{endpointUri.Host}:{endpointUri.Port}";
        }

        var client = new MinioClient()
            .WithEndpoint(endpoint)
            .WithCredentials(accessKey, secretKey);

        if (secure)
        {
            client.WithSSL();
        }

        return client.Build();
    });

    builder.Services.AddSingleton<IAmazonS3>(_ => new AmazonS3Client(
        RegionEndpoint.GetBySystemName(builder.Configuration["S3:Region"] ?? "eu-north-1")));
    builder.Services.AddScoped<IStorageService, RoutedStorageService>();
}

// Authentication
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Authority = builder.Configuration["IdentityOption:Authority"];
        options.Audience = builder.Configuration["IdentityOption:Audience"];
        options.RequireHttpsMetadata = false;
    });

builder.Services.AddAuthorization();

// Configure request size limit for file uploads (25MB total)
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 25 * 1024 * 1024; // 25MB
});

builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 25 * 1024 * 1024; // 25MB
});

var app = builder.Build();

app.Logger.LogInformation(
    "PhotoStock storage configured. Provider: {Provider}, MinioEndpoint: {MinioEndpoint}, MinioBucket: {MinioBucket}, S3Bucket: {S3Bucket}",
    useLocalStorage ? "LocalStorage" : "Kubernetes-routed MinIO/S3",
    minioEndpoint,
    builder.Configuration["Minio:BucketName"] ?? "gamegaraj",
    builder.Configuration["S3:BucketName"] ?? "gamegaraj-storage-654822778084");

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// Serve static files from wwwroot (for photos)
app.UseStaticFiles();

app.UseHttpsRedirection();

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

// OpenTelemetry Prometheus /metrics endpoint
app.UsePrometheusMetrics();

app.MapControllers();

app.Run();
