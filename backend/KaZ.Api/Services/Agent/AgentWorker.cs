using System.Threading.Channels;
using KaZ.Api.Data;
using KaZ.Api.Repositories;

namespace KaZ.Api.Services.Agent;

public sealed record AgentJob(Guid BusinessId, Guid RunId);

/// <summary>Antrean di memori. Run yang belum selesai saat aplikasi mati ditandai gagal ketika aplikasi hidup lagi.</summary>
public sealed class AgentJobQueue
{
    private readonly Channel<AgentJob> _jobs = Channel.CreateUnbounded<AgentJob>();

    public void Add(AgentJob job) => _jobs.Writer.TryWrite(job);

    public IAsyncEnumerable<AgentJob> ReadAllAsync(CancellationToken cancellationToken) => _jobs.Reader.ReadAllAsync(cancellationToken);
}

/// <summary>Menjalankan agen di luar permintaan HTTP, supaya halaman bisa menampilkan langkahnya satu per satu.</summary>
public sealed class AgentWorker(AgentJobQueue queue, IServiceScopeFactory scopes, ILogger<AgentWorker> logger) : BackgroundService
{
    private const int MaxParallelRuns = 4;

    /// <summary>Ditunggu sebelum server menerima permintaan, supaya run baru tidak ikut ditandai gagal.</summary>
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var count = await scope.ServiceProvider.GetRequiredService<AgentRepository>()
                .FailInterruptedRunsAsync(DateTimeOffset.UtcNow, cancellationToken);
            if (count > 0) logger.LogWarning("{Count} run terputus ditandai gagal.", count);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "Run lama yang terputus belum bisa ditandai gagal.");
        }
        await base.StartAsync(cancellationToken);
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Parallel.ForEachAsync(queue.ReadAllAsync(stoppingToken),
            new ParallelOptions { MaxDegreeOfParallelism = MaxParallelRuns, CancellationToken = stoppingToken },
            async (job, cancellationToken) => await ProcessAsync(job, cancellationToken));

    /// <summary>Tidak melempar kesalahan, supaya satu run yang gagal tidak menghentikan run lain.</summary>
    public async Task ProcessAsync(AgentJob job, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        // Harus diisi sebelum AppDbContext dibuat. Tanpa ini semua kueri mengembalikan nol baris.
        scope.ServiceProvider.GetRequiredService<JobBusiness>().Use(job.BusinessId);
        try
        {
            await scope.ServiceProvider.GetRequiredService<AgentService>().ExecuteAsync(job.RunId, cancellationToken);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Agen {RunId} berhenti karena kesalahan.", job.RunId);
        }
    }
}
