using System.Diagnostics;

namespace KaZ.Api.Services.Agent;

/// <summary>Batas waktu total satu proses agen. Token-nya membatalkan panggilan LLM yang sedang berjalan.</summary>
/// <remarks>Waktu menunggu batas pemakaian per menit (429) tidak dihitung, tetapi punya batas sendiri.</remarks>
public sealed class TimeBudget : IDisposable
{
    private static readonly TimeSpan MaxWaiting = TimeSpan.FromMinutes(5);
    private readonly TimeSpan _limit;
    private readonly TimeSpan _maxWaiting;
    private readonly CancellationToken _requestToken;
    private readonly CancellationTokenSource _source;
    private readonly Stopwatch _active = Stopwatch.StartNew();
    private TimeSpan _waited;

    /// <param name="maxWaiting">Total waktu menunggu 429 yang diizinkan. Nol berarti langsung gagal.</param>
    public TimeBudget(TimeSpan limit, CancellationToken requestToken, TimeSpan? maxWaiting = null)
    {
        _maxWaiting = maxWaiting ?? MaxWaiting;
        _limit = limit;
        _requestToken = requestToken;
        _source = CancellationTokenSource.CreateLinkedTokenSource(requestToken);
        _source.CancelAfter(limit);
    }

    public CancellationToken Token => _source.Token;

    /// <summary>True jika waktunya habis. False jika pengguna sendiri yang membatalkan permintaan.</summary>
    public bool IsExpired => _source.IsCancellationRequested && !_requestToken.IsCancellationRequested;

    /// <summary>Menunggu tanpa mengurangi jatah waktu. False jika total waktu tunggu akan melewati batas.</summary>
    public async Task<bool> TryWaitAsync(TimeSpan delay)
    {
        if (_waited + delay > _maxWaiting) return false;

        _active.Stop();
        _source.CancelAfter(Timeout.InfiniteTimeSpan);
        await Task.Delay(delay, Token);
        _waited += delay;
        _active.Start();
        var remaining = _limit - _active.Elapsed;
        _source.CancelAfter(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero);
        return true;
    }

    public void Dispose() => _source.Dispose();
}
