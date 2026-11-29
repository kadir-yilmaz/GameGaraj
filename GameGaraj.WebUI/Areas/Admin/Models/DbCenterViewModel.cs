namespace GameGaraj.WebUI.Areas.Admin.Models
{
    public class DbCenterViewModel
    {
        public string ActiveCenter { get; set; } = "kadirserver";
        public string ActiveHost { get; set; } = string.Empty;
        public string RunningEnvironmentLabel { get; set; } = string.Empty;
        public string KadirServerHost { get; set; } = string.Empty;
        public string AwsDbHost { get; set; } = string.Empty;
        public bool IsKubernetesMode { get; set; }
        public DateTime? LastSwitchedAtUtc { get; set; }
        public string S3BucketName { get; set; } = string.Empty;
        public string S3BackupPrefix { get; set; } = string.Empty;
        public bool S3Online { get; set; }
        public string? S3StatusMessage { get; set; }
        public List<DbServiceHealthRow> Services { get; set; } = new();
        public List<S3BackupItem> Backups { get; set; } = new();
    }

    public class DbServiceHealthRow
    {
        public string Key { get; set; } = string.Empty;
        public string Owner { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public int Port { get; set; }
        public int KadirServerPort { get; set; }
        public string SelectedTarget { get; set; } = "kadirserver";
        public bool SupportsBackup { get; set; }
        public bool KadirServerOnline { get; set; }
        public bool AwsDbOnline { get; set; }
    }

    public class S3BackupItem
    {
        public string Key { get; set; } = string.Empty;
        public string ServiceFolder { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public long SizeBytes { get; set; }
        public DateTime LastModifiedUtc { get; set; }

        public string FormattedSize =>
            SizeBytes >= 1024 * 1024 ? $"{SizeBytes / (1024.0 * 1024.0):F2} MB" :
            SizeBytes >= 1024 ? $"{SizeBytes / 1024.0:F1} KB" :
            $"{SizeBytes} B";
    }

    public class MediaFileItem
    {
        public string Key { get; set; } = string.Empty;
        public long SizeBytes { get; set; }
        public DateTime LastModifiedUtc { get; set; }
        public string Reason { get; set; } = "Eksik";

        public string FormattedSize =>
            SizeBytes >= 1024 * 1024 ? $"{SizeBytes / (1024.0 * 1024.0):F2} MB" :
            SizeBytes >= 1024 ? $"{SizeBytes / 1024.0:F1} KB" :
            $"{SizeBytes} B";
    }

    public class MediaSyncDiffResult
    {
        public bool Success { get; set; }
        public string? Error { get; set; }
        public int MinioTotalCount { get; set; }
        public int S3TotalCount { get; set; }
        public int AlreadySyncedCount { get; set; }
        public long AlreadySyncedBytes { get; set; }
        public List<MediaFileItem> MissingInS3 { get; set; } = new();
        public List<MediaFileItem> OnlyInS3 { get; set; } = new();
        public long MissingInS3Bytes => MissingInS3.Sum(x => x.SizeBytes);
        public long OnlyInS3Bytes => OnlyInS3.Sum(x => x.SizeBytes);
    }

    public class MediaSyncProgress
    {
        public bool IsRunning { get; set; }
        public string Direction { get; set; } = string.Empty;
        public string Status { get; set; } = "Hazır";
        public int TotalCount { get; set; }
        public int CompletedCount { get; set; }
        public int SkippedCount { get; set; }
        public int FailedCount { get; set; }
        public long TotalBytes { get; set; }
        public long TransferredBytes { get; set; }
        public string? CurrentFile { get; set; }
        public string? LastError { get; set; }
        public DateTime? StartedAtUtc { get; set; }
        public DateTime? FinishedAtUtc { get; set; }
        public List<string> Logs { get; set; } = new();
    }
}
