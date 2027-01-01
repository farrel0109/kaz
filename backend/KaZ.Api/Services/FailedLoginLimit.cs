using Microsoft.Extensions.Options;

namespace KaZ.Api.Services;

/// <summary>Membatasi kode salah per alamat IP. Hitungannya di memori, jadi mulai dari nol saat aplikasi hidup lagi.</summary>
public sealed class FailedLoginLimit(TimeProvider clock, IOptions<BusinessOptions> options)
{
    private readonly Dictionary<string, (DateTimeOffset EndsAt, int Count)> _failures = [];

    /// <summary>
    /// Percobaan dihitung gagal sejak awal, lalu dibatalkan lewat Release jika kodenya benar.
    /// Dengan begitu, permintaan bersamaan tidak bisa melewati batas. Hasilnya sisa waktu tunggu, atau null jika boleh mencoba.
    /// </summary>
    public TimeSpan? TryReserve(string address)
    {
        var now = clock.GetUtcNow();
        lock (_failures)
        {
            foreach (var old in _failures.Where(f => f.Value.EndsAt <= now).Select(f => f.Key).ToList()) _failures.Remove(old);
            var (endsAt, count) = _failures.GetValueOrDefault(address, (now + options.Value.FailedLoginsWindow, 0));
            if (count >= options.Value.FailedLoginsPerIp) return endsAt - now;
            _failures[address] = (endsAt, count + 1);
            return null;
        }
    }

    public void Release(string address)
    {
        lock (_failures)
        {
            if (_failures.TryGetValue(address, out var failure) && failure.Count > 0) _failures[address] = failure with { Count = failure.Count - 1 };
        }
    }
}
