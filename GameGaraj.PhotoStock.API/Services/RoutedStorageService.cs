using Amazon.S3;
using Amazon.S3.Model;
using GameGaraj.PhotoStock.API.Models;
using Microsoft.AspNetCore.Http;
using Minio;
using Minio.DataModel.Args;
using System.Net.Http.Headers;
using System.Text.Json;

namespace GameGaraj.PhotoStock.API.Services;

/// <summary>
/// Routes writes to the storage target selected by the DbCenter admin panel.
/// The Endpoints annotation is the shared source of truth across API replicas.
/// </summary>
public sealed class RoutedStorageService : IStorageService
{
    private const string K8sTokenPath = "/var/run/secrets/kubernetes.io/serviceaccount/token";
    private const string MinioTargetAnnotation = "gamegaraj.io/minio-target";
    private readonly IMinioClient _minio;
    private readonly IAmazonS3 _s3;
    private readonly IConfiguration _configuration;
    private readonly ILogger<RoutedStorageService> _logger;

    public RoutedStorageService(
        IMinioClient minio,
        IAmazonS3 s3,
        IConfiguration configuration,
        ILogger<RoutedStorageService> logger)
    {
        _minio = minio;
        _s3 = s3;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<string> UploadFileAsync(IFormFile file, string fileName, CancellationToken cancellationToken)
    {
        var objectName = $"photos/{Path.GetFileName(fileName)}";
        if (await IsAwsS3SelectedAsync(cancellationToken))
        {
            var key = BuildS3Key(objectName);
            await using var stream = file.OpenReadStream();
            await _s3.PutObjectAsync(new PutObjectRequest
            {
                BucketName = GetS3Bucket(),
                Key = key,
                InputStream = stream,
                ContentType = file.ContentType,
                AutoCloseStream = false
            }, cancellationToken);

            _logger.LogInformation("Photo uploaded to AWS S3 bucket {BucketName} as {ObjectKey}", GetS3Bucket(), key);
            return objectName;
        }

        var bucket = _configuration["Minio:BucketName"] ?? "gamegaraj";
        await using var minioStream = file.OpenReadStream();
        var putArgs = new PutObjectArgs()
            .WithBucket(bucket)
            .WithObject(objectName)
            .WithStreamData(minioStream)
            .WithObjectSize(file.Length)
            .WithContentType(file.ContentType);
        await _minio.PutObjectAsync(putArgs, cancellationToken);

        _logger.LogInformation("Photo uploaded to MinIO bucket {BucketName} as {ObjectKey}", bucket, objectName);
        return objectName;
    }

    public async Task DeleteFileAsync(string fileName, CancellationToken cancellationToken)
    {
        var objectName = $"photos/{Path.GetFileName(fileName)}";
        if (await IsAwsS3SelectedAsync(cancellationToken))
        {
            await _s3.DeleteObjectAsync(new DeleteObjectRequest
            {
                BucketName = GetS3Bucket(),
                Key = BuildS3Key(objectName)
            }, cancellationToken);
            return;
        }

        await _minio.RemoveObjectAsync(new RemoveObjectArgs()
            .WithBucket(_configuration["Minio:BucketName"] ?? "gamegaraj")
            .WithObject(objectName), cancellationToken);
    }

    public async Task<StorageHealthResult> CheckHealthAsync(CancellationToken cancellationToken)
    {
        var useS3 = await IsAwsS3SelectedAsync(cancellationToken);
        if (useS3)
        {
            var bucket = GetS3Bucket();
            try
            {
                await _s3.ListObjectsV2Async(new ListObjectsV2Request
                {
                    BucketName = bucket,
                    MaxKeys = 1
                }, cancellationToken);
                return new StorageHealthResult(true, "AWS S3", bucket, "Selected S3 bucket is reachable.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AWS S3 storage health check failed for bucket {BucketName}", bucket);
                return new StorageHealthResult(false, "AWS S3", bucket, ex.Message);
            }
        }

        var minioBucket = _configuration["Minio:BucketName"] ?? "gamegaraj";
        try
        {
            var exists = await _minio.BucketExistsAsync(new BucketExistsArgs().WithBucket(minioBucket), cancellationToken);
            return new StorageHealthResult(exists, "MinIO", minioBucket,
                exists ? "Selected MinIO bucket is reachable." : $"MinIO bucket '{minioBucket}' does not exist.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "MinIO storage health check failed for bucket {BucketName}", minioBucket);
            return new StorageHealthResult(false, "MinIO", minioBucket, ex.Message);
        }
    }

    private async Task<bool> IsAwsS3SelectedAsync(CancellationToken cancellationToken)
    {
        // Outside Kubernetes (local development), keep the existing MinIO behavior.
        if (!File.Exists(K8sTokenPath))
            return false;

        var namespaceName = _configuration["Storage:K8sNamespace"] ?? "default";
        var endpointName = _configuration["Storage:K8sEndpointName"] ?? "gamegaraj-db-gateway";
        var url = $"https://kubernetes.default.svc/api/v1/namespaces/{namespaceName}/endpoints/{endpointName}";
        var token = await File.ReadAllTextAsync(K8sTokenPath, cancellationToken);

        using var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(3) };
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Could not read selected media target from Kubernetes: {(int)response.StatusCode} {response.ReasonPhrase}.");

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        if (document.RootElement.TryGetProperty("metadata", out var metadata) &&
            metadata.TryGetProperty("annotations", out var annotations) &&
            annotations.TryGetProperty(MinioTargetAnnotation, out var target))
        {
            var value = target.GetString();
            if (string.Equals(value, "aws", StringComparison.OrdinalIgnoreCase))
                return true;
            if (string.Equals(value, "kadirserver", StringComparison.OrdinalIgnoreCase))
                return false;
        }

        // Existing clusters created before the annotation was added can still infer
        // the selected target from the gateway endpoint address.
        var addresses = document.RootElement.TryGetProperty("subsets", out var subsets) && subsets.GetArrayLength() > 0
            ? subsets[0].GetProperty("addresses")
            : default;
        var endpointIp = addresses.ValueKind == JsonValueKind.Array && addresses.GetArrayLength() > 0
            ? addresses[0].GetProperty("ip").GetString()
            : null;
        return !string.IsNullOrWhiteSpace(endpointIp) &&
               string.Equals(endpointIp, _configuration["Storage:AwsDbHost"], StringComparison.OrdinalIgnoreCase);
    }

    private string GetS3Bucket() => _configuration["S3:BucketName"] ?? "gamegaraj-storage-654822778084";

    private string BuildS3Key(string objectName)
    {
        var mapped = objectName.StartsWith("photos/", StringComparison.OrdinalIgnoreCase)
            ? "images/" + objectName["photos/".Length..]
            : objectName;
        return GetS3MediaPrefix() + mapped;
    }

    private string GetS3MediaPrefix()
    {
        var prefix = (_configuration["S3:MediaPrefix"] ?? string.Empty).Trim().TrimStart('/');
        if (string.IsNullOrEmpty(prefix))
            return string.Empty;

        return prefix.EndsWith('/') ? prefix : prefix + "/";
    }
}
