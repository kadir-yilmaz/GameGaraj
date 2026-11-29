using GameGaraj.WebUI.Services.Concrete;

namespace GameGaraj.WebUI.Services.Hosted
{
    public class MediaFailoverMonitorService : BackgroundService
    {
        private readonly DbCenterService _dbCenterService;
        private readonly ILogger<MediaFailoverMonitorService> _logger;

        public MediaFailoverMonitorService(
            DbCenterService dbCenterService,
            ILogger<MediaFailoverMonitorService> logger)
        {
            _dbCenterService = dbCenterService;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await _dbCenterService.RefreshMediaFailoverStateAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "[MediaFailover] Durum yenileme hatasi");
                }

                await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);
            }
        }
    }
}
