using Amazon;
using Amazon.S3;
using Amazon.S3.Model;
using GameGaraj.WebUI.Areas.Admin.Models;
using GameGaraj.WebUI.Settings;
using Microsoft.Extensions.Options;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace GameGaraj.WebUI.Services.Concrete
{
    public class DbCenterService
    {
        private const string K8sTokenPath = "/var/run/secrets/kubernetes.io/serviceaccount/token";
        private const string MinioTargetAnnotation = "gamegaraj.io/minio-target";
        private readonly DbCenterSettings _settings;
        private readonly IConfiguration _configuration;
        private readonly IWebHostEnvironment _env;
        private readonly ILogger<DbCenterService> _logger;
        private readonly object _stateLock = new();
        private string _activeCenter;
        private readonly Dictionary<string, string> _serviceTargets = new(StringComparer.OrdinalIgnoreCase);
        private DateTime? _lastSwitchedAtUtc;
        private volatile bool _kadirMinioHealthy = true;
        private volatile string _minioTarget = "kadirserver";

        public DbCenterService(
            IOptions<DbCenterSettings> settings,
            IConfiguration configuration,
            IWebHostEnvironment env,
            ILogger<DbCenterService> logger)
        {
            _settings = settings.Value;
            _settings.Services = _settings.Services
                .GroupBy(s => s.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.Last())
                .ToList();
            _configuration = configuration;
            _env = env;
            _logger = logger;
            _activeCenter = string.Equals(_settings.DefaultCenter, "aws", StringComparison.OrdinalIgnoreCase)
                ? "aws"
                : "kadirserver";
            foreach (var svc in _settings.Services)
            {
                _serviceTargets[svc.Key] = _activeCenter;
            }
        }

        public async Task<DbCenterViewModel> GetStatusAsync(CancellationToken ct = default)
        {
            var isK8s = File.Exists(K8sTokenPath);
            string? realK8sIp = null;
            var redisUrl = _configuration["ConnectionStrings:Redis"] ?? _configuration["RedisUrl"] ?? string.Empty;
            var identityUri = _configuration["ServiceApiSettings:IdentityBaseUri"] ?? string.Empty;
            var isLocalDocker = !isK8s && (
                redisUrl.Contains("localhost", StringComparison.OrdinalIgnoreCase) ||
                redisUrl.Contains("127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
                identityUri.Contains("localhost", StringComparison.OrdinalIgnoreCase) ||
                _env.IsDevelopment());

            if (isK8s)
            {
                var (epIp, epMinioTarget) = await TryGetK8sEndpointInfoAsync(ct);
                realK8sIp = epIp;
                if (!string.IsNullOrWhiteSpace(realK8sIp))
                {
                    var resolvedCenter = string.Equals(realK8sIp, _settings.AwsDbHost, StringComparison.OrdinalIgnoreCase)
                        ? "aws"
                        : (string.Equals(realK8sIp, _settings.KadirServerHost, StringComparison.OrdinalIgnoreCase)
                            ? "kadirserver"
                            : "custom");
                    var resolvedMinio = string.Equals(epMinioTarget, "aws", StringComparison.OrdinalIgnoreCase)
                        ? "aws"
                        : (string.Equals(epMinioTarget, "kadirserver", StringComparison.OrdinalIgnoreCase)
                            ? "kadirserver"
                            : resolvedCenter);
                    _minioTarget = resolvedMinio;
                    lock (_stateLock)
                    {
                        _activeCenter = resolvedCenter;
                        foreach (var k in _serviceTargets.Keys.ToList())
                            _serviceTargets[k] = string.Equals(k, "minio", StringComparison.OrdinalIgnoreCase)
                                ? resolvedMinio
                                : resolvedCenter;
                    }
                }
            }
            else
            {
                SyncFromLocalProxyConfig();
            }

            string currentCenter;
            Dictionary<string, string> targetsSnapshot;
            DateTime? lastSwitched;
            lock (_stateLock)
            {
                var distinct = _serviceTargets
                    .Where(kv => !string.Equals(kv.Key, "minio", StringComparison.OrdinalIgnoreCase))
                    .Select(kv => kv.Value)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                _activeCenter = distinct.Count == 1 ? distinct[0] : "mixed";
                currentCenter = _activeCenter;
                targetsSnapshot = new Dictionary<string, string>(_serviceTargets, StringComparer.OrdinalIgnoreCase);
                lastSwitched = _lastSwitchedAtUtc;
            }

            var (backups, s3Online, s3Msg) = await ListS3BackupsAsync(ct);

            var healthTasks = _settings.Services.Select(async svc =>
            {
                var kadirPort = svc.KadirServerPort ?? svc.Port;
                Task<bool> kadirTask;
                Task<bool> awsTask;

                if (string.Equals(svc.Key, "minio", StringComparison.OrdinalIgnoreCase))
                {
                    kadirTask = CheckHttpHealthAsync(_settings.KadirMinioHealthUrl, ct);
                    awsTask = Task.FromResult(s3Online);
                }
                else
                {
                    var awsPort = svc.AwsPort ?? svc.Port;
                    kadirTask = CheckTcpPortAsync(_settings.KadirServerHost, kadirPort, ct);
                    awsTask = string.IsNullOrWhiteSpace(_settings.AwsDbHost)
                        ? Task.FromResult(false)
                        : CheckTcpPortAsync(_settings.AwsDbHost, awsPort, ct);
                }

                await Task.WhenAll(kadirTask, awsTask);
                return new DbServiceHealthRow
                {
                    Key = svc.Key,
                    Owner = svc.Owner,
                    Name = svc.Name,
                    Port = svc.Port,
                    KadirServerPort = kadirPort,
                    SelectedTarget = targetsSnapshot.TryGetValue(svc.Key, out var sel) ? sel : "kadirserver",
                    SupportsBackup = svc.SupportsBackup,
                    KadirServerOnline = kadirTask.Result,
                    AwsDbOnline = awsTask.Result
                };
            });

            var healthRows = (await Task.WhenAll(healthTasks)).ToList();

            return new DbCenterViewModel
            {
                ActiveCenter = currentCenter,
                ActiveHost = !string.IsNullOrWhiteSpace(realK8sIp)
                    ? realK8sIp
                    : (currentCenter == "aws" ? _settings.AwsDbHost : (currentCenter == "kadirserver" ? _settings.KadirServerHost : "Karma (Servis Bazli)")),
                RunningEnvironmentLabel = isK8s
                    ? "K3s Cluster (Production)"
                    : (isLocalDocker ? "Local Docker Proxy" : _env.EnvironmentName),
                KadirServerHost = _settings.KadirServerHost,
                AwsDbHost = _settings.AwsDbHost,
                IsKubernetesMode = isK8s,
                LastSwitchedAtUtc = lastSwitched,
                S3BucketName = _settings.S3BucketName,
                S3BackupPrefix = _settings.S3BackupPrefix,
                S3Online = s3Online,
                S3StatusMessage = s3Msg,
                Services = healthRows,
                Backups = backups
            };
        }

        public async Task<(bool Success, string Message)> SwitchCenterAsync(string targetCenter, CancellationToken ct = default)
        {
            var normalized = targetCenter?.Trim().ToLowerInvariant();
            if (normalized != "kadirserver" && normalized != "aws")
                return (false, "Gecersiz merkez secimi.");

            var allTargets = _settings.Services.ToDictionary(s => s.Key, _ => normalized, StringComparer.OrdinalIgnoreCase);
            return await ApplyServiceTargetsAsync(allTargets, ct);
        }

        public async Task<(bool Success, string Message)> ApplyServiceTargetsAsync(Dictionary<string, string> requestedTargets, CancellationToken ct = default)
        {
            var normalizedTargets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var svc in _settings.Services)
            {
                var chosen = requestedTargets.TryGetValue(svc.Key, out var val) &&
                             string.Equals(val?.Trim(), "aws", StringComparison.OrdinalIgnoreCase)
                    ? "aws"
                    : "kadirserver";
                normalizedTargets[svc.Key] = chosen;
            }

            var databaseTargets = normalizedTargets
                .Where(kv => !string.Equals(kv.Key, "minio", StringComparison.OrdinalIgnoreCase))
                .Select(kv => kv.Value)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (File.Exists(K8sTokenPath) && databaseTargets.Count > 1)
                return (false, "Kubernetes DB gateway tek bir IP kullaniyor; veritabani servisleri ayri ayri yonlendirilemez. DB secimlerini ayni merkezde birlestirin. MinIO/S3 hedefi ayri secilebilir.");

            if (databaseTargets.Contains("aws", StringComparer.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(_settings.AwsDbHost))
                return (false, "AWS DB IP adresi (DbCenter:AwsDbHost) henuz tanimlanmamis.");

            string? proxyNote = null;
            var minioTarget = normalizedTargets.TryGetValue("minio", out var mt) ? mt : "kadirserver";
            _minioTarget = minioTarget;

            if (File.Exists(K8sTokenPath))
            {
                var databaseCenter = databaseTargets[0];
                var targetHost = databaseCenter == "aws" ? _settings.AwsDbHost : _settings.KadirServerHost;
                var patched = await TryPatchK8sEndpointIpAsync(targetHost, minioTarget, ct);
                if (!patched)
                    return (false, "Kubernetes Endpoints guncellenemedi (RBAC veya erisim hatasi).");
            }
            else
            {
                proxyNote = await TryUpdateAndReloadLocalProxyAsync(normalizedTargets, ct);
            }

            lock (_stateLock)
            {
                foreach (var kv in normalizedTargets)
                    _serviceTargets[kv.Key] = kv.Value;

                var distinct = _serviceTargets
                    .Where(kv => !string.Equals(kv.Key, "minio", StringComparison.OrdinalIgnoreCase))
                    .Select(kv => kv.Value)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                _activeCenter = distinct.Count == 1 ? distinct[0] : "mixed";
                _lastSwitchedAtUtc = DateTime.UtcNow;
            }

            var awsCount = normalizedTargets.Values.Count(v => v == "aws");
            var kadirCount = normalizedTargets.Count - awsCount;
            return (true, $"Servis hedefleri guncellendi (KadirServer: {kadirCount}, AWS: {awsCount}).{proxyNote}");
        }

        public async Task<(bool Success, string Message)> BackupToS3Async(string serviceKey, string sourceCenter = "kadirserver", CancellationToken ct = default)
        {
            var svc = _settings.Services.FirstOrDefault(s =>
                string.Equals(s.Key, serviceKey, StringComparison.OrdinalIgnoreCase) && s.SupportsBackup);
            if (svc == null)
                return (false, "Bu servis icin yedekleme desteklenmiyor.");

            var isAws = string.Equals(sourceCenter, "aws", StringComparison.OrdinalIgnoreCase);
            var host = isAws ? _settings.AwsDbHost : _settings.KadirServerHost;
            var port = isAws ? (svc.AwsPort ?? svc.Port) : (svc.KadirServerPort ?? svc.Port);
            var dbName = isAws ? svc.AwsDbName : svc.KadirDbName;
            var dbUser = isAws ? svc.AwsDbUser : svc.KadirDbUser;
            var dbPass = isAws ? svc.AwsDbPass : svc.KadirDbPass;

            if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(dbName))
                return (false, $"{svc.Owner} icin kaynak baglanti bilgisi eksik.");

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "docker",
                    Arguments = $"run --rm -e PGPASSWORD={dbPass} postgres:16-alpine pg_dump -h {host} -p {port} -U {dbUser} --clean --if-exists --no-owner --no-acl -Fp {dbName}",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Docker pg_dump baslatilamadi.");
                using var ms = new MemoryStream();
                var copyTask = proc.StandardOutput.BaseStream.CopyToAsync(ms, ct);
                var errTask = proc.StandardError.ReadToEndAsync(ct);
                await Task.WhenAll(copyTask, errTask);
                await proc.WaitForExitAsync(ct);

                if (proc.ExitCode != 0)
                    return (false, $"{svc.Owner} yedekleme hatasi: {errTask.Result}");

                var sizeKb = ms.Length / 1024.0;
                ms.Position = 0;
                var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
                var s3Key = $"{_settings.S3BackupPrefix}{svc.Key}/{svc.Key}-{sourceCenter}-{stamp}.sql";

                using var s3 = CreateS3Client();
                await s3.PutObjectAsync(new PutObjectRequest
                {
                    BucketName = _settings.S3BucketName,
                    Key = s3Key,
                    InputStream = ms,
                    ContentType = "application/sql"
                }, ct);

                return (true, $"{svc.Owner} ({dbName}) S3'e yedeklendi: {Path.GetFileName(s3Key)} ({sizeKb:F1} KB)");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "S3 backup hatasi: {Service}", serviceKey);
                return (false, $"{svc.Owner} yedeklenemedi: {ex.Message}");
            }
        }

        public async Task<(bool Success, string Message)> BackupAllToS3Async(string sourceCenter = "kadirserver", CancellationToken ct = default)
        {
            var targets = _settings.Services.Where(s => s.SupportsBackup).ToList();
            var ok = new List<string>();
            var fail = new List<string>();

            foreach (var svc in targets)
            {
                var (success, msg) = await BackupToS3Async(svc.Key, sourceCenter, ct);
                if (success) ok.Add(svc.Key);
                else fail.Add($"{svc.Key}: {msg}");
            }

            if (fail.Count == 0)
                return (true, $"Tum DB'ler ({string.Join(", ", ok)}) basariyla S3'e yedeklendi.");
            return (ok.Count > 0, $"Basarili: {ok.Count}, Hatali: {string.Join(" | ", fail)}");
        }

        public async Task<(bool Success, string Message)> RestoreFromS3Async(string key, string targetCenter = "aws", CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(key) || !key.StartsWith(_settings.S3BackupPrefix, StringComparison.Ordinal))
                return (false, "Gecersiz yedek anahtari.");

            var rel = key.Substring(_settings.S3BackupPrefix.Length);
            var folder = rel.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            var svc = _settings.Services.FirstOrDefault(s =>
                string.Equals(s.Key, folder, StringComparison.OrdinalIgnoreCase) && s.SupportsBackup);
            if (svc == null)
                return (false, $"Yedek klasoru ({folder}) icin servis tanimi bulunamadi.");

            var isAws = string.Equals(targetCenter, "aws", StringComparison.OrdinalIgnoreCase);
            var host = isAws ? _settings.AwsDbHost : _settings.KadirServerHost;
            var port = isAws ? (svc.AwsPort ?? svc.Port) : (svc.KadirServerPort ?? svc.Port);
            var dbName = isAws ? svc.AwsDbName : svc.KadirDbName;
            var dbUser = isAws ? svc.AwsDbUser : svc.KadirDbUser;
            var dbPass = isAws ? svc.AwsDbPass : svc.KadirDbPass;

            if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(dbName))
                return (false, $"{svc.Owner} icin hedef baglanti bilgisi eksik.");

            try
            {
                using var s3 = CreateS3Client();
                using var obj = await s3.GetObjectAsync(_settings.S3BucketName, key, ct);

                var psi = new ProcessStartInfo
                {
                    FileName = "docker",
                    Arguments = $"run -i --rm -e PGPASSWORD={dbPass} postgres:16-alpine psql -v ON_ERROR_STOP=0 -h {host} -p {port} -U {dbUser} -d {dbName}",
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Docker psql baslatilamadi.");
                await obj.ResponseStream.CopyToAsync(proc.StandardInput.BaseStream, ct);
                proc.StandardInput.Close();

                var outTask = proc.StandardOutput.ReadToEndAsync(ct);
                var errTask = proc.StandardError.ReadToEndAsync(ct);
                await Task.WhenAll(outTask, errTask);
                await proc.WaitForExitAsync(ct);

                if (proc.ExitCode != 0)
                    return (false, $"{svc.Owner} restore hatasi: {errTask.Result}");

                var targetLabel = isAws ? $"AWS ({host})" : $"KadirServer ({host})";
                return (true, $"{Path.GetFileName(key)} basariyla {targetLabel} / {dbName} icine restore edildi.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "S3 restore hatasi: {Key}", key);
                return (false, $"Restore basarisiz: {ex.Message}");
            }
        }

        public async Task<(bool Success, string Message)> DeleteS3BackupAsync(string key, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(key) || !key.StartsWith(_settings.S3BackupPrefix, StringComparison.Ordinal))
                return (false, "Gecersiz yedek anahtari.");

            try
            {
                using var s3 = CreateS3Client();
                await s3.DeleteObjectAsync(_settings.S3BucketName, key, ct);
                return (true, $"S3 yedegi silindi: {Path.GetFileName(key)}");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "S3 yedek silme hatasi: {Key}", key);
                return (false, $"S3 yedegi silinemedi: {ex.Message}");
            }
        }

        private async Task<(List<S3BackupItem> Items, bool Online, string? Message)> ListS3BackupsAsync(CancellationToken ct)
        {
            try
            {
                using var s3 = CreateS3Client();
                var resp = await s3.ListObjectsV2Async(new ListObjectsV2Request
                {
                    BucketName = _settings.S3BucketName,
                    Prefix = _settings.S3BackupPrefix,
                    MaxKeys = 50
                }, ct);

                var items = (resp.S3Objects ?? new List<S3Object>())
                    .Where(o => !o.Key.EndsWith('/'))
                    .OrderByDescending(o => o.LastModified)
                    .Select(o =>
                    {
                        var rel = o.Key.StartsWith(_settings.S3BackupPrefix, StringComparison.Ordinal)
                            ? o.Key.Substring(_settings.S3BackupPrefix.Length)
                            : o.Key;
                        var folder = rel.Contains('/') ? rel.Split('/')[0] : "genel";
                        return new S3BackupItem
                        {
                            Key = o.Key,
                            ServiceFolder = folder,
                            FileName = Path.GetFileName(o.Key),
                            SizeBytes = o.Size ?? 0,
                            LastModifiedUtc = (o.LastModified ?? DateTime.UtcNow).ToUniversalTime()
                        };
                    })
                    .ToList();

                return (items, true, items.Count == 0 ? "S3 baglantisi aktif. Henuz DB yedegi yuklenmemis." : null);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "S3 yedekleri listelenemedi");
                return (new List<S3BackupItem>(), false, $"S3 baglantisi kurulamadigi icin yedekler listelenemedi: {ex.Message}");
            }
        }

        private AmazonS3Client CreateS3Client()
        {
            var region = RegionEndpoint.GetBySystemName(_settings.AwsRegion);
            return new AmazonS3Client(region);
        }

        private static async Task<bool> CheckHttpHealthAsync(string url, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
                using var resp = await http.GetAsync(url, ct);
                return resp.IsSuccessStatusCode;
            }
            catch
            {
                return false;
            }
        }

        private static async Task<bool> CheckTcpPortAsync(string host, int port, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(host)) return false;
            try
            {
                using var client = new TcpClient();
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromMilliseconds(1200));
                await client.ConnectAsync(host, port, cts.Token);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private async Task<(string? Ip, string? MinioTarget)> TryGetK8sEndpointInfoAsync(CancellationToken ct)
        {
            try
            {
                using var http = CreateK8sHttpClient();
                var url = $"https://kubernetes.default.svc/api/v1/namespaces/{_settings.K8sNamespace}/endpoints/{_settings.K8sEndpointName}";
                var resp = await http.GetAsync(url, ct);
                if (!resp.IsSuccessStatusCode) return (null, null);

                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
                string? ip = null;
                string? minioTarget = null;

                if (doc.RootElement.TryGetProperty("subsets", out var subsets) && subsets.GetArrayLength() > 0)
                {
                    var addresses = subsets[0].GetProperty("addresses");
                    if (addresses.GetArrayLength() > 0)
                        ip = addresses[0].GetProperty("ip").GetString();
                }

                if (doc.RootElement.TryGetProperty("metadata", out var meta) &&
                    meta.TryGetProperty("annotations", out var annotations) &&
                    annotations.TryGetProperty(MinioTargetAnnotation, out var mtProp))
                {
                    minioTarget = mtProp.GetString();
                }

                return (ip, minioTarget);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "K8s Endpoints okunamadi");
            }
            return (null, null);
        }

        private async Task<bool> TryPatchK8sEndpointIpAsync(string newIp, string minioTarget, CancellationToken ct)
        {
            try
            {
                var (previousIp, _) = await TryGetK8sEndpointInfoAsync(ct);

                using var http = CreateK8sHttpClient();
                var url = $"https://kubernetes.default.svc/api/v1/namespaces/{_settings.K8sNamespace}/endpoints/{_settings.K8sEndpointName}";
                var ports = _settings.Services
                    .Where(s => !string.Equals(s.Key, "minio", StringComparison.OrdinalIgnoreCase))
                    .Select(s =>
                    {
                        var p = s.KadirServerPort ?? s.Port;
                        return new { name = $"p{p}", port = p, protocol = "TCP" };
                    });
                var patchBody = new
                {
                    metadata = new
                    {
                        annotations = new Dictionary<string, string>
                        {
                            [MinioTargetAnnotation] = minioTarget
                        }
                    },
                    subsets = new[]
                    {
                        new
                        {
                            addresses = new[] { new { ip = newIp } },
                            ports
                        }
                    }
                };

                var req = new HttpRequestMessage(HttpMethod.Patch, url)
                {
                    Content = new StringContent(JsonSerializer.Serialize(patchBody), Encoding.UTF8, "application/strategic-merge-patch+json")
                };
                var resp = await http.SendAsync(req, ct);
                if (!resp.IsSuccessStatusCode) return false;

                if (!string.Equals(previousIp, newIp, StringComparison.OrdinalIgnoreCase))
                {
                    await TryRestartK8sDeploymentsAsync(http, ct);
                }
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "K8s Endpoints guncellenemedi");
                return false;
            }
        }

        private async Task TryRestartK8sDeploymentsAsync(HttpClient http, CancellationToken ct)
        {
            try
            {
                var listUrl = $"https://kubernetes.default.svc/apis/apps/v1/namespaces/{_settings.K8sDeploymentsNamespace}/deployments";
                var listResp = await http.GetAsync(listUrl, ct);
                if (!listResp.IsSuccessStatusCode) return;

                using var doc = JsonDocument.Parse(await listResp.Content.ReadAsStringAsync(ct));
                if (!doc.RootElement.TryGetProperty("items", out var items)) return;

                var restartedAt = DateTime.UtcNow.ToString("o");
                var patchJson = JsonSerializer.Serialize(new
                {
                    spec = new
                    {
                        template = new
                        {
                            metadata = new
                            {
                                annotations = new Dictionary<string, string>
                                {
                                    ["kubectl.kubernetes.io/restartedAt"] = restartedAt
                                }
                            }
                        }
                    }
                });

                foreach (var item in items.EnumerateArray())
                {
                    var name = item.GetProperty("metadata").GetProperty("name").GetString();
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    if (name.Contains("webui", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("cloudflared", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var patchUrl = $"{listUrl}/{name}";
                    var req = new HttpRequestMessage(HttpMethod.Patch, patchUrl)
                    {
                        Content = new StringContent(patchJson, Encoding.UTF8, "application/strategic-merge-patch+json")
                    };
                    await http.SendAsync(req, ct);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "K8s deployment rollout restart sirasinda uyari");
            }
        }

        private string? ResolveLocalProxyConfigPath()
        {
            if (string.IsNullOrWhiteSpace(_settings.LocalProxyConfigPath)) return null;
            var full = Path.GetFullPath(Path.Combine(_env.ContentRootPath, _settings.LocalProxyConfigPath));
            return File.Exists(full) ? full : null;
        }

        private void SyncFromLocalProxyConfig()
        {
            try
            {
                var path = ResolveLocalProxyConfigPath();
                if (path == null) return;
                var lines = File.ReadAllLines(path);
                lock (_stateLock)
                {
                    foreach (var line in lines)
                    {
                        var trimmed = line.Trim();
                        if (trimmed.StartsWith("# service:", StringComparison.OrdinalIgnoreCase))
                        {
                            var parts = trimmed.Substring("# service:".Length).Split('=', 2);
                            if (parts.Length == 2)
                            {
                                var key = parts[0].Trim();
                                var val = parts[1].Trim().ToLowerInvariant();
                                if (_serviceTargets.ContainsKey(key) && (val == "aws" || val == "kadirserver"))
                                    _serviceTargets[key] = val;
                            }
                        }
                    }
                }
            }
            catch { }
        }

        private async Task<string> TryUpdateAndReloadLocalProxyAsync(Dictionary<string, string> targets, CancellationToken ct)
        {
            var path = ResolveLocalProxyConfigPath();
            if (path == null) return string.Empty;

            var sb = new StringBuilder();
            sb.AppendLine("worker_processes auto;");
            sb.AppendLine();
            sb.AppendLine("events {");
            sb.AppendLine("    worker_connections 1024;");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine("stream {");
            foreach (var svc in _settings.Services)
            {
                var center = targets.TryGetValue(svc.Key, out var c) ? c : "kadirserver";
                var host = center == "aws" ? _settings.AwsDbHost : _settings.KadirServerHost;
                var upstreamPort = center == "kadirserver"
                    ? (svc.KadirServerPort ?? svc.Port)
                    : (svc.AwsPort ?? svc.Port);
                sb.AppendLine($"    # service:{svc.Key}={center}");
                sb.AppendLine("    server {");
                sb.AppendLine($"        listen {svc.Port};");
                sb.AppendLine($"        proxy_pass {host}:{upstreamPort};");
                sb.AppendLine("    }");
            }
            sb.AppendLine("}");

            await File.WriteAllTextAsync(path, sb.ToString(), ct);

            try
            {
                using var proc = Process.Start(new ProcessStartInfo
                {
                    FileName = "docker",
                    Arguments = $"restart {_settings.LocalProxyContainerName}",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                if (proc != null)
                {
                    await proc.WaitForExitAsync(ct);
                    if (proc.ExitCode == 0)
                        return " (nginx proxy yeniden baslatildi, eski baglantilar sifirlandi)";
                }
                return " (nginx.conf guncellendi; proxy container baslatilinca aktif olur)";
            }
            catch
            {
                return " (nginx.conf guncellendi)";
            }
        }

        private static HttpClient CreateK8sHttpClient()
        {
            var token = File.ReadAllText(K8sTokenPath).Trim();
            var handler = new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
            };
            var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return client;
        }

        // ═══════════════════════════════════════════════════════════════════════
        // MinIO <-> AWS S3 Artimli (Incremental) Gorsel Senkronizasyonu
        // ═══════════════════════════════════════════════════════════════════════
        private readonly object _mediaSyncLock = new();
        private MediaSyncProgress _mediaSyncProgress = new();

        public MediaSyncProgress GetMediaSyncProgress()
        {
            lock (_mediaSyncLock)
            {
                return new MediaSyncProgress
                {
                    IsRunning = _mediaSyncProgress.IsRunning,
                    Direction = _mediaSyncProgress.Direction,
                    Status = _mediaSyncProgress.Status,
                    TotalCount = _mediaSyncProgress.TotalCount,
                    CompletedCount = _mediaSyncProgress.CompletedCount,
                    SkippedCount = _mediaSyncProgress.SkippedCount,
                    FailedCount = _mediaSyncProgress.FailedCount,
                    TotalBytes = _mediaSyncProgress.TotalBytes,
                    TransferredBytes = _mediaSyncProgress.TransferredBytes,
                    CurrentFile = _mediaSyncProgress.CurrentFile,
                    LastError = _mediaSyncProgress.LastError,
                    StartedAtUtc = _mediaSyncProgress.StartedAtUtc,
                    FinishedAtUtc = _mediaSyncProgress.FinishedAtUtc,
                    Logs = _mediaSyncProgress.Logs.ToList()
                };
            }
        }

        private void AppendSyncLog(string message)
        {
            var line = $"[{DateTime.Now:HH:mm:ss}] {message}";
            lock (_mediaSyncLock)
            {
                _mediaSyncProgress.Logs.Add(line);
                if (_mediaSyncProgress.Logs.Count > 500)
                    _mediaSyncProgress.Logs.RemoveAt(0);
            }
        }

        private AmazonS3Client CreateMinioClient()
        {
            var endpoint = !string.IsNullOrWhiteSpace(_settings.MinioEndpoint)
                ? _settings.MinioEndpoint
                : $"http://{_settings.KadirServerHost}:9000";
            var accessKey = !string.IsNullOrWhiteSpace(_settings.MinioAccessKey)
                ? _settings.MinioAccessKey
                : (Environment.GetEnvironmentVariable("Minio__AccessKey") ?? "");
            var secretKey = !string.IsNullOrWhiteSpace(_settings.MinioSecretKey)
                ? _settings.MinioSecretKey
                : (Environment.GetEnvironmentVariable("Minio__SecretKey") ?? "");

            if (string.IsNullOrWhiteSpace(accessKey) || string.IsNullOrWhiteSpace(secretKey))
                throw new InvalidOperationException("MinIO erisim bilgileri (DbCenter:MinioAccessKey / MinioSecretKey) tanimli degil.");

            var cfg = new AmazonS3Config
            {
                ServiceURL = endpoint,
                ForcePathStyle = true,
                Timeout = TimeSpan.FromMinutes(10)
            };
            return new AmazonS3Client(new Amazon.Runtime.BasicAWSCredentials(accessKey, secretKey), cfg);
        }

        private static async Task<Dictionary<string, S3Object>> ListAllObjectsAsync(
            AmazonS3Client client,
            string bucket,
            string prefix,
            CancellationToken ct,
            bool mapImagesToPhotos = false)
        {
            var result = new Dictionary<string, S3Object>(StringComparer.Ordinal);
            string? token = null;
            do
            {
                var req = new ListObjectsV2Request
                {
                    BucketName = bucket,
                    Prefix = prefix,
                    ContinuationToken = token
                };
                var resp = await client.ListObjectsV2Async(req, ct);
                foreach (var obj in resp.S3Objects ?? new List<S3Object>())
                {
                    if (string.IsNullOrEmpty(obj.Key) || obj.Key.EndsWith('/')) continue;
                    var relativeKey = !string.IsNullOrEmpty(prefix) && obj.Key.StartsWith(prefix, StringComparison.Ordinal)
                        ? obj.Key[prefix.Length..]
                        : obj.Key;
                    if (relativeKey.StartsWith("invoices/", StringComparison.OrdinalIgnoreCase) ||
                        relativeKey.StartsWith("db-backups/", StringComparison.OrdinalIgnoreCase) ||
                        relativeKey.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (mapImagesToPhotos && relativeKey.StartsWith("images/", StringComparison.OrdinalIgnoreCase))
                        relativeKey = "photos/" + relativeKey["images/".Length..];
                    result[relativeKey] = obj;
                }
                token = resp.IsTruncated == true ? resp.NextContinuationToken : null;
            } while (!string.IsNullOrEmpty(token));

            return result;
        }

        private string GetNormalizedS3MediaPrefix()
        {
            var prefix = (_settings.S3MediaPrefix ?? string.Empty).Trim().TrimStart('/');
            if (string.IsNullOrEmpty(prefix))
                return string.Empty;
            return prefix.EndsWith('/') ? prefix : prefix + "/";
        }

        private static string MapToS3MediaKey(string mediaPrefix, string relativeKey)
        {
            var mapped = relativeKey.StartsWith("photos/", StringComparison.OrdinalIgnoreCase)
                ? "images/" + relativeKey["photos/".Length..]
                : relativeKey;
            return mediaPrefix + mapped;
        }

        public async Task<MediaSyncDiffResult> CompareMinioAndS3Async(CancellationToken ct = default)
        {
            var diff = new MediaSyncDiffResult();
            try
            {
                var mediaPrefix = GetNormalizedS3MediaPrefix();

                using var minio = CreateMinioClient();
                using var s3 = CreateS3Client();

                var minioTask = ListAllObjectsAsync(minio, _settings.MinioBucketName, string.Empty, ct);
                var s3Task = ListAllObjectsAsync(s3, _settings.S3BucketName, mediaPrefix, ct, mapImagesToPhotos: true);
                await Task.WhenAll(minioTask, s3Task);

                var minioMap = await minioTask;
                var s3Map = await s3Task;

                diff.MinioTotalCount = minioMap.Count;
                diff.S3TotalCount = s3Map.Count;

                foreach (var (key, mObj) in minioMap.OrderBy(kv => kv.Key))
                {
                    if (s3Map.TryGetValue(key, out var sObj) && sObj.Size == mObj.Size)
                    {
                        diff.AlreadySyncedCount++;
                        diff.AlreadySyncedBytes += mObj.Size ?? 0;
                    }
                    else
                    {
                        diff.MissingInS3.Add(new MediaFileItem
                        {
                            Key = key,
                            SizeBytes = mObj.Size ?? 0,
                            LastModifiedUtc = (mObj.LastModified ?? DateTime.UtcNow).ToUniversalTime(),
                            Reason = s3Map.ContainsKey(key) ? "Boyut Farklı" : "S3'te Yok"
                        });
                    }
                }

                foreach (var (key, sObj) in s3Map.OrderBy(kv => kv.Key))
                {
                    if (!minioMap.ContainsKey(key))
                    {
                        diff.OnlyInS3.Add(new MediaFileItem
                        {
                            Key = key,
                            SizeBytes = sObj.Size ?? 0,
                            LastModifiedUtc = (sObj.LastModified ?? DateTime.UtcNow).ToUniversalTime(),
                            Reason = "MinIO'da Yok"
                        });
                    }
                }

                diff.Success = true;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[DbCenter] MinIO/S3 karsilastirma hatasi");
                diff.Success = false;
                diff.Error = $"Karşılaştırma başarısız: {ex.Message}";
            }
            return diff;
        }

        public (bool Started, string Message) StartMediaSync(string direction)
        {
            var normalized = string.Equals(direction, "s3-to-minio", StringComparison.OrdinalIgnoreCase)
                ? "s3-to-minio"
                : "minio-to-s3";

            lock (_mediaSyncLock)
            {
                if (_mediaSyncProgress.IsRunning)
                    return (false, "Halihazırda devam eden bir görsel senkronizasyonu var.");

                _mediaSyncProgress = new MediaSyncProgress
                {
                    IsRunning = true,
                    Direction = normalized,
                    Status = "Farklar taranıyor...",
                    StartedAtUtc = DateTime.UtcNow
                };
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    var diff = await CompareMinioAndS3Async(CancellationToken.None);
                    if (!diff.Success)
                    {
                        lock (_mediaSyncLock)
                        {
                            _mediaSyncProgress.IsRunning = false;
                            _mediaSyncProgress.Status = "Hata";
                            _mediaSyncProgress.LastError = diff.Error;
                            _mediaSyncProgress.FinishedAtUtc = DateTime.UtcNow;
                        }
                        return;
                    }

                    var filesToCopy = normalized == "minio-to-s3" ? diff.MissingInS3 : diff.OnlyInS3;
                    var totalBytes = filesToCopy.Sum(f => f.SizeBytes);
                    lock (_mediaSyncLock)
                    {
                        _mediaSyncProgress.TotalCount = filesToCopy.Count;
                        _mediaSyncProgress.TotalBytes = totalBytes;
                        _mediaSyncProgress.SkippedCount = diff.AlreadySyncedCount;
                        _mediaSyncProgress.Status = filesToCopy.Count == 0
                            ? "Tüm dosyalar zaten eşit, kopyalanacak fark yok."
                            : $"Kopyalanıyor (0 / {filesToCopy.Count})...";
                    }
                    AppendSyncLog($"Tarama tamamlandı: {filesToCopy.Count} dosya aktarılacak ({totalBytes / (1024.0 * 1024.0):F2} MB), {diff.AlreadySyncedCount} aynı dosya atlandı.");

                    if (filesToCopy.Count == 0)
                    {
                        lock (_mediaSyncLock)
                        {
                            _mediaSyncProgress.IsRunning = false;
                            _mediaSyncProgress.FinishedAtUtc = DateTime.UtcNow;
                        }
                        return;
                    }

                    var mediaPrefix = GetNormalizedS3MediaPrefix();

                    using var minio = CreateMinioClient();
                    var s3Cfg = new AmazonS3Config
                    {
                        RegionEndpoint = RegionEndpoint.GetBySystemName(_settings.AwsRegion),
                        Timeout = TimeSpan.FromMinutes(10)
                    };
                    using var s3 = new AmazonS3Client(s3Cfg);
                    using var sem = new SemaphoreSlim(2);

                    var copyTasks = filesToCopy.Select(async file =>
                    {
                        await sem.WaitAsync();
                        try
                        {
                            lock (_mediaSyncLock)
                            {
                                _mediaSyncProgress.CurrentFile = file.Key;
                            }

                            var srcClient = normalized == "minio-to-s3" ? minio : s3;
                            var dstClient = normalized == "minio-to-s3" ? s3 : minio;
                            var srcBucket = normalized == "minio-to-s3" ? _settings.MinioBucketName : _settings.S3BucketName;
                            var dstBucket = normalized == "minio-to-s3" ? _settings.S3BucketName : _settings.MinioBucketName;
                            var s3Key = MapToS3MediaKey(mediaPrefix, file.Key);
                            var srcKey = normalized == "minio-to-s3" ? file.Key : s3Key;
                            var dstKey = normalized == "minio-to-s3" ? s3Key : file.Key;

                            Exception? lastEx = null;
                            for (int attempt = 1; attempt <= 2; attempt++)
                            {
                                try
                                {
                                    using var getResp = await srcClient.GetObjectAsync(srcBucket, srcKey);
                                    using var ms = new MemoryStream();
                                    await getResp.ResponseStream.CopyToAsync(ms);
                                    ms.Position = 0;

                                    await dstClient.PutObjectAsync(new PutObjectRequest
                                    {
                                        BucketName = dstBucket,
                                        Key = dstKey,
                                        InputStream = ms,
                                        ContentType = getResp.Headers.ContentType ?? "application/octet-stream",
                                        AutoCloseStream = false
                                    });

                                    lastEx = null;
                                    break;
                                }
                                catch (Exception ex) when (attempt < 2)
                                {
                                    lastEx = ex;
                                    AppendSyncLog($"↻ Tekrar deneniyor ({attempt}/2): {file.Key} — {ex.Message}");
                                    await Task.Delay(1500);
                                }
                                catch (Exception ex)
                                {
                                    lastEx = ex;
                                }
                            }

                            if (lastEx != null)
                            {
                                _logger.LogWarning(lastEx, "[DbCenter] Media sync dosya hatasi: {Key}", file.Key);
                                AppendSyncLog($"✗ HATA: {file.Key} ({file.FormattedSize}) — {lastEx.GetType().Name}: {lastEx.Message}");
                                lock (_mediaSyncLock)
                                {
                                    _mediaSyncProgress.FailedCount++;
                                    _mediaSyncProgress.LastError = $"{file.Key}: {lastEx.Message}";
                                }
                            }
                            else
                            {
                                AppendSyncLog($"✓ OK: {file.Key} ({file.FormattedSize})");
                                lock (_mediaSyncLock)
                                {
                                    _mediaSyncProgress.CompletedCount++;
                                    _mediaSyncProgress.TransferredBytes += file.SizeBytes;
                                    _mediaSyncProgress.Status = $"Kopyalanıyor ({_mediaSyncProgress.CompletedCount} / {_mediaSyncProgress.TotalCount})...";
                                }
                            }
                        }
                        finally
                        {
                            sem.Release();
                        }
                    });

                    await Task.WhenAll(copyTasks);

                    lock (_mediaSyncLock)
                    {
                        _mediaSyncProgress.IsRunning = false;
                        _mediaSyncProgress.CurrentFile = null;
                        _mediaSyncProgress.FinishedAtUtc = DateTime.UtcNow;
                        _mediaSyncProgress.Status = _mediaSyncProgress.FailedCount == 0
                            ? $"Tamamlandı: {_mediaSyncProgress.CompletedCount} dosya aktarıldı, {_mediaSyncProgress.SkippedCount} aynı dosya atlandı."
                            : $"Tamamlandı ({_mediaSyncProgress.FailedCount} hata): {_mediaSyncProgress.CompletedCount} dosya aktarıldı.";
                    }
                    AppendSyncLog($"--- {_mediaSyncProgress.Status} ---");
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "[DbCenter] Media sync genel hata");
                    lock (_mediaSyncLock)
                    {
                        _mediaSyncProgress.IsRunning = false;
                        _mediaSyncProgress.Status = "Hata";
                        _mediaSyncProgress.LastError = ex.Message;
                        _mediaSyncProgress.FinishedAtUtc = DateTime.UtcNow;
                    }
                }
            });

            return (true, "Görsel senkronizasyonu arka planda başlatıldı.");
        }

        public bool IsMediaUsingS3()
        {
            return string.Equals(_minioTarget, "aws", StringComparison.OrdinalIgnoreCase) || !_kadirMinioHealthy;
        }

        public string GetEffectivePhotoBaseUrl(string? configuredPhotoBaseUrl)
        {
            // Keep browser requests on this WebUI host so media failover can take effect
            // without requiring the page or persisted product URLs to change.
            return "/media";
        }

        public async Task RefreshMediaFailoverStateAsync(CancellationToken ct = default)
        {
            if (File.Exists(K8sTokenPath))
            {
                var (epIp, epMinioTarget) = await TryGetK8sEndpointInfoAsync(ct);
                if (!string.IsNullOrWhiteSpace(epMinioTarget))
                {
                    _minioTarget = string.Equals(epMinioTarget, "aws", StringComparison.OrdinalIgnoreCase)
                        ? "aws"
                        : "kadirserver";
                }
                else if (!string.IsNullOrWhiteSpace(epIp))
                {
                    _minioTarget = string.Equals(epIp, _settings.AwsDbHost, StringComparison.OrdinalIgnoreCase)
                        ? "aws"
                        : "kadirserver";
                }
            }

            if (string.IsNullOrWhiteSpace(_settings.KadirMinioHealthUrl))
            {
                _kadirMinioHealthy = false;
                return;
            }

            var healthy = await CheckHttpHealthAsync(_settings.KadirMinioHealthUrl, ct);
            if (_kadirMinioHealthy != healthy)
            {
                _logger.LogWarning("[DbCenter] KadirServer MinIO saglik durumu degisti: {Healthy} (aktif hedef: {Target})", healthy, _minioTarget);
                _kadirMinioHealthy = healthy;
            }
        }

        public async Task<(Stream Stream, string ContentType, IDisposable Owner)?> OpenMediaStreamAsync(string relativeKey, CancellationToken ct = default)
        {
            var normalizedKey = (relativeKey ?? string.Empty).TrimStart('/').Replace('\\', '/');
            if (string.IsNullOrWhiteSpace(normalizedKey) || normalizedKey.Contains("..", StringComparison.Ordinal))
                return null;

            if (IsMediaUsingS3())
            {
                // AWS is an explicit storage target. Do not silently query MinIO when
                // the object is missing in S3; that hides incomplete media migrations.
                return await TryOpenFromS3Async(normalizedKey, ct);
            }

            var fromMinio = await TryOpenFromMinioAsync(normalizedKey, ct);
            if (fromMinio != null)
                return fromMinio;

            // MinIO is the configured target but may not contain every object yet.
            return await TryOpenFromS3Async(normalizedKey, ct);
        }

        private async Task<(Stream Stream, string ContentType, IDisposable Owner)?> TryOpenFromS3Async(string normalizedKey, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(_settings.S3BucketName))
                return null;

            var mediaPrefix = GetNormalizedS3MediaPrefix();

            var s3 = CreateS3Client();
            try
            {
                var s3Key = MapToS3MediaKey(mediaPrefix, normalizedKey);
                var resp = await s3.GetObjectAsync(_settings.S3BucketName, s3Key, ct);
                var contentType = ResolveMediaContentType(normalizedKey, resp.Headers?.ContentType);
                return (resp.ResponseStream, contentType, new CompositeDisposable(resp, s3));
            }
            catch (Exception ex)
            {
                s3.Dispose();
                _logger.LogWarning(ex, "[MediaProxy] S3 okuma basarisiz: {Key}", normalizedKey);
                return null;
            }
        }

        private async Task<(Stream Stream, string ContentType, IDisposable Owner)?> TryOpenFromMinioAsync(string normalizedKey, CancellationToken ct)
        {
            try
            {
                var minio = CreateMinioClient();
                try
                {
                    var resp = await minio.GetObjectAsync(_settings.MinioBucketName, normalizedKey, ct);
                    var contentType = ResolveMediaContentType(normalizedKey, resp.Headers?.ContentType);
                    return (resp.ResponseStream, contentType, new CompositeDisposable(resp, minio));
                }
                catch
                {
                    minio.Dispose();
                    throw;
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "[MediaProxy] MinIO okuma basarisiz: {Key}", normalizedKey);
                return null;
            }
        }

        private static string ResolveMediaContentType(string key, string? headerContentType)
        {
            if (!string.IsNullOrWhiteSpace(headerContentType) &&
                !string.Equals(headerContentType, "application/octet-stream", StringComparison.OrdinalIgnoreCase))
            {
                return headerContentType;
            }

            return Path.GetExtension(key).ToLowerInvariant() switch
            {
                ".jpg" or ".jpeg" => "image/jpeg",
                ".png" => "image/png",
                ".webp" => "image/webp",
                ".gif" => "image/gif",
                ".svg" => "image/svg+xml",
                ".pdf" => "application/pdf",
                _ => "application/octet-stream"
            };
        }

        private sealed class CompositeDisposable(params IDisposable[] items) : IDisposable
        {
            public void Dispose()
            {
                foreach (var item in items)
                {
                    try { item.Dispose(); } catch { }
                }
            }
        }
    }
}
