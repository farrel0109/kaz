namespace KaZ.Api.Services.Chat;

/// <summary>Batas Tanya KaZ, diisi dari bagian "Chat" di konfigurasi. Jatahnya terpisah dari jalan agen. Penjelasannya ada di docs/deploy.md.</summary>
public sealed class ChatOptions
{
    public int MaxLength { get; set; }
    public int MaxToolCalls { get; set; }

    /// <summary>Per sesi untuk demo, per hari menurut zona usaha untuk usaha nyata.</summary>
    public int MessagesPerBusiness { get; set; }

    /// <summary>Untuk seluruh aplikasi per hari UTC. Nilai 0 mematikan chat.</summary>
    public int MessagesPerDay { get; set; }

    /// <summary>Jarak terpendek antara dua pesan dari satu usaha.</summary>
    public TimeSpan MinInterval { get; set; }

    /// <summary>Batas waktu satu jawaban.</summary>
    public TimeSpan MaxDuration { get; set; }

    public bool IsValid() =>
        MaxLength > 0 && MaxToolCalls > 0 && MessagesPerBusiness > 0 && MessagesPerDay >= 0
        && MinInterval > TimeSpan.Zero && MaxDuration > TimeSpan.Zero;
}
