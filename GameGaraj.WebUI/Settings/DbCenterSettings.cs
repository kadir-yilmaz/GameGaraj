namespace GameGaraj.WebUI.Settings
{
    public class DbCenterSettings
    {
        public string DefaultCenter { get; set; } = "kadirserver";
        public string KadirServerHost { get; set; } = "100.100.32.3";
        public string AwsDbHost { get; set; } = "";
        public string S3BucketName { get; set; } = "udemy-eks-photos-a8726997";
        public string S3BackupPrefix { get; set; } = "gamegaraj-db-backups/";
        public string S3MediaPrefix { get; set; } = "gamegaraj-media/";
        public string AwsRegion { get; set; } = "eu-north-1";
        public string MinioEndpoint { get; set; } = "https://minio.kadiryilmaz.online";
        public string MinioBucketName { get; set; } = "gamegaraj";
        public string MinioAccessKey { get; set; } = "";
        public string MinioSecretKey { get; set; } = "";
        public string K8sNamespace { get; set; } = "default";
        public string K8sDeploymentsNamespace { get; set; } = "gamegaraj";
        public string K8sEndpointName { get; set; } = "gamegaraj-db-gateway";
        public string LocalProxyConfigPath { get; set; } = "../infra/local-proxy/nginx.conf";
        public string LocalProxyContainerName { get; set; } = "gamegaraj-db-proxy";
        public string KadirMinioHealthUrl { get; set; } = "https://minio.kadiryilmaz.online/minio/health/live";
        public List<DbServiceEndpoint> Services { get; set; } = new()
        {
            new() { Key = "orderdb", Owner = "Order.API", Name = "Order DB (SQL Server)", Port = 1433 },
            new() { Key = "campaigndb", Owner = "Campaign.API", Name = "Campaign DB (SQL Server)", Port = 1434 },
            new()
            {
                Key = "catalogdb", Owner = "Catalog.API", Name = "Catalog DB (Postgres)", Port = 5434,
                SupportsBackup = true,
                KadirDbName = "GameGarajCatalogDb",
                AwsDbName = "GameGarajCatalogDb"
            },
            new()
            {
                Key = "reviewdb", Owner = "Review.API", Name = "Review DB (Postgres)", Port = 5435, KadirServerPort = 5436, AwsPort = 5436,
                SupportsBackup = true,
                KadirDbName = "GameGarajReviewDb",
                AwsDbName = "GameGarajReviewDb"
            },
            new()
            {
                Key = "discussiondb", Owner = "Discussion.API", Name = "Discussion DB (Postgres)", Port = 5436, KadirServerPort = 5437, AwsPort = 5437,
                SupportsBackup = true,
                KadirDbName = "discussiondb",
                AwsDbName = "discussiondb"
            },
            new()
            {
                Key = "keycloakdb", Owner = "Keycloak", Name = "Keycloak DB (Postgres)", Port = 5433,
                SupportsBackup = true,
                KadirDbName = "keycloak",
                AwsDbName = "keycloak"
            },
            new() { Key = "redis", Owner = "Basket / WebUI", Name = "Redis", Port = 6380 },
            new() { Key = "rabbitmq", Owner = "MassTransit", Name = "RabbitMQ", Port = 5672 },
            new() { Key = "keycloak", Owner = "Identity / Auth", Name = "Keycloak", Port = 8080 },
            new() { Key = "elasticsearch", Owner = "Search.API", Name = "Elasticsearch", Port = 9201 },
            new() { Key = "minio", Owner = "PhotoStock.API", Name = "MinIO (Object Storage)", Port = 9000 }
        };
    }

    public class DbServiceEndpoint
    {
        public string Key { get; set; } = string.Empty;
        public string Owner { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public int Port { get; set; }
        public int? KadirServerPort { get; set; }
        public int? AwsPort { get; set; }
        public bool SupportsBackup { get; set; }
        public string? KadirDbName { get; set; }
        public string? KadirDbUser { get; set; }
        public string? KadirDbPass { get; set; }
        public string? AwsDbName { get; set; }
        public string? AwsDbUser { get; set; }
        public string? AwsDbPass { get; set; }
    }
}
