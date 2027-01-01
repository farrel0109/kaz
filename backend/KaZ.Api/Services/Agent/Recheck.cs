using System.Collections.Concurrent;
using KaZ.Api.Data;
using KaZ.Api.Repositories;
using Microsoft.Extensions.Options;

namespace KaZ.Api.Services.Agent;

/// <summary>Perubahan data yang bisa membuat rencana usang. Beberapa perubahan bisa digabung dalam satu pemeriksaan.</summary>
[Flags]
public enum DataChange
{
    InvoiceAdded = 1,
    PurchaseOrderAdded = 2,
    CashAdded = 4,
    InvoicePaid = 8,
    PurchaseOrderPaid = 16,
    ForecastHappened = 32,
    ForecastMoved = 64,
    ForecastRemoved = 128,
    GoalChanged = 256,
    SupplierAnswered = 512,
    PartlyPaid = 1024,

    /// <summary>Tidak ada yang mengubah data. Harinya berganti, jadi janji atau perkiraan bisa saja sudah lewat.</summary>
    MorningCheck = 2048
}

public enum RecheckResult
{
    /// <summary>Target aman, atau pemilik sedang memutuskan aturan.</summary>
    NotNeeded,
    Started,

    /// <summary>Agen lain masih berjalan, jadi pemeriksaan ditunda.</summary>
    Busy,
    LimitReached
}

public sealed record PendingRecheck(DataChange Changes, DateTimeOffset DueAt);

/// <summary>
/// Pemeriksaan yang menunggu data tenang, paling banyak satu per usaha. Disimpan di memori seperti AgentJobQueue.
/// Hanya diisi oleh perubahan data dari pemilik dan pemeriksaan pagi, bukan oleh agen, jadi agen tidak bisa memicu dirinya sendiri.
/// </summary>
public sealed class RecheckQueue(TimeProvider clock, IOptions<DemoOptions> options)
{
    private readonly ConcurrentDictionary<Guid, PendingRecheck> _pending = new();

    private DateTimeOffset NextDue => clock.GetUtcNow() + options.Value.RecheckDelay;

    /// <summary>Setiap perubahan mengulang waktu tunggu dari awal.</summary>
    public void Add(Guid businessId, DataChange change) => _pending.AddOrUpdate(businessId,
        _ => new PendingRecheck(change, NextDue), (_, old) => new PendingRecheck(old.Changes | change, NextDue));

    /// <summary>Untuk pemicu berkala. Pemeriksaan yang sudah menunggu tidak diundur lagi.</summary>
    public void AddIfIdle(Guid businessId, DataChange change) => _pending.TryAdd(businessId, new PendingRecheck(change, NextDue));

    /// <summary>Tetap true selama pemeriksaannya sedang dikerjakan, supaya halaman tidak berhenti menunggu terlalu cepat.</summary>
    public bool IsPending(Guid businessId) => _pending.ContainsKey(businessId);

    public List<KeyValuePair<Guid, PendingRecheck>> GetDue()
    {
        var now = clock.GetUtcNow();
        return [.. _pending.Where(p => p.Value.DueAt <= now)];
    }

    /// <summary>Tidak menghapus apa pun jika ada perubahan baru selama pemeriksaan berjalan.</summary>
    public void Complete(KeyValuePair<Guid, PendingRecheck> done) => _pending.TryRemove(done);

    public void Postpone(KeyValuePair<Guid, PendingRecheck> busy) =>
        _pending.TryUpdate(busy.Key, busy.Value with { DueAt = NextDue }, busy.Value);
}

/// <summary>Menjalankan pemeriksaan yang waktu tunggunya sudah lewat.</summary>
public sealed class RecheckWorker(RecheckQueue queue, IServiceScopeFactory scopes, ILogger<RecheckWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(500);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Tick);
        while (await timer.WaitForNextTickAsync(stoppingToken)) await ProcessDueAsync(stoppingToken);
    }

    /// <summary>Tidak melempar kesalahan, supaya satu usaha yang bermasalah tidak menghentikan pemeriksaan usaha lain.</summary>
    public async Task ProcessDueAsync(CancellationToken cancellationToken)
    {
        foreach (var due in queue.GetDue())
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                // Harus diisi sebelum AppDbContext dibuat. Tanpa ini semua kueri mengembalikan nol baris.
                scope.ServiceProvider.GetRequiredService<JobBusiness>().Use(due.Key);
                var result = await scope.ServiceProvider.GetRequiredService<AgentService>().RecheckAsync(due.Value.Changes, cancellationToken);
                if (result == RecheckResult.Busy)
                {
                    queue.Postpone(due);
                    continue;
                }
                // Dicatat setelah selesai, jadi pemeriksaan yang terputus karena server mati diulang saat server hidup lagi.
                if (due.Value.Changes.HasFlag(DataChange.MorningCheck))
                    await scope.ServiceProvider.GetRequiredService<AgentRepository>().MarkMorningCheckedAsync(cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError(exception, "Pemeriksaan ulang untuk usaha {BusinessId} gagal.", due.Key);
            }
            queue.Complete(due);
        }
    }
}
