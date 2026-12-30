using KaZ.Api.Repositories;
using Microsoft.Extensions.Options;

namespace KaZ.Api.Services;

/// <summary>Menghapus sesi demo yang sudah lewat masa berlakunya, saat aplikasi mulai lalu berkala.</summary>
public sealed class DemoCleanupWorker(
    IServiceScopeFactory scopes, IOptions<DemoOptions> options, ILogger<DemoCleanupWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.CleanupInterval);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var deleted = await scope.ServiceProvider.GetRequiredService<DemoSessionRepository>()
                    .DeleteExpiredAsync(DateTimeOffset.UtcNow, stoppingToken);
                if (deleted > 0) logger.LogInformation("{Count} sesi demo kedaluwarsa dihapus.", deleted);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(exception, "Pembersihan sesi demo gagal, dicoba lagi di putaran berikutnya.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
