namespace KaZ.Api.Services;

/// <summary>Batas sesi demo, diisi dari bagian "Demo" di konfigurasi. Penjelasannya ada di docs/deploy.md.</summary>
public sealed class DemoOptions
{
    public TimeSpan SessionLifetime { get; set; }
    public TimeSpan CleanupInterval { get; set; }
    public int SessionsPerIp { get; set; }
    public TimeSpan SessionsPerIpWindow { get; set; }
    public int RunsPerSession { get; set; }

    /// <summary>Invoice, PO, dan perkiraan kas yang boleh ditambahkan di satu sesi.</summary>
    public int RowsPerSession { get; set; }

    /// <summary>Untuk semua pengunjung bersama-sama, dihitung per hari UTC. Nilai 0 mematikan agen.</summary>
    public int RunsPerDay { get; set; }

    /// <summary>Jeda tanpa perubahan data sebelum agen memeriksa ulang sendiri, supaya beberapa input hanya memicu satu pemeriksaan.</summary>
    public TimeSpan RecheckDelay { get; set; }

    public bool IsValid() =>
        SessionLifetime > TimeSpan.Zero && CleanupInterval > TimeSpan.Zero && SessionsPerIpWindow > TimeSpan.Zero && RecheckDelay > TimeSpan.Zero
        && SessionsPerIp > 0 && RunsPerSession > 0 && RowsPerSession > 0 && RunsPerDay >= 0;
}
