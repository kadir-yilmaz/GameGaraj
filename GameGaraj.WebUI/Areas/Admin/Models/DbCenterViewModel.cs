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
}
