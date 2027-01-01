namespace KaZ.Api.Services;

/// <summary>Batas usaha nyata, diisi dari bagian "Business" di konfigurasi. Penjelasannya ada di docs/deploy.md.</summary>
public sealed class BusinessOptions
{
    /// <summary>False menutup pembuatan usaha baru. Usaha yang sudah ada tetap bisa masuk.</summary>
    public bool IsCreationOpen { get; set; }
    public int CreationsPerIp { get; set; }
    public TimeSpan CreationsPerIpWindow { get; set; }
    public int FailedLoginsPerIp { get; set; }
    public TimeSpan FailedLoginsWindow { get; set; }

    /// <summary>Invoice, PO, dan perkiraan kas di satu usaha.</summary>
    public int RowsPerBusiness { get; set; }

    /// <summary>Jalan agen satu usaha per hari, menurut zona waktu usahanya.</summary>
    public int RunsPerDay { get; set; }

    /// <summary>Untuk semua usaha nyata bersama-sama per hari UTC. Sisa Demo:RunsPerDay selalu tersedia untuk demo.</summary>
    public int SharedRunsPerDay { get; set; }

    /// <summary>Jam mulai pemeriksaan pagi di zona usaha.</summary>
    public TimeSpan MorningCheckAt { get; set; }

    /// <summary>Jarak antar pencarian usaha yang belum diperiksa hari ini.</summary>
    public TimeSpan MorningCheckInterval { get; set; }

    /// <summary>Usaha yang halamannya tidak dibuka selama ini tidak diperiksa, supaya tidak menghabiskan jatah.</summary>
    public TimeSpan MorningCheckOpenedWithin { get; set; }

    public bool IsValid() =>
        CreationsPerIpWindow > TimeSpan.Zero && FailedLoginsWindow > TimeSpan.Zero
        && MorningCheckAt > TimeSpan.Zero && MorningCheckAt < TimeSpan.FromDays(1)
        && MorningCheckInterval > TimeSpan.Zero && MorningCheckOpenedWithin > TimeSpan.Zero
        && CreationsPerIp > 0 && FailedLoginsPerIp > 0 && RowsPerBusiness > 0 && RunsPerDay > 0 && SharedRunsPerDay >= 0;
}
