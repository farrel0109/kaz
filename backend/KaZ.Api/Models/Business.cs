using System.ComponentModel.DataAnnotations;

namespace KaZ.Api.Models;

/// <summary>Zona waktu Indonesia. Nilainya dipakai sebagai teks di database dan API.</summary>
public enum BusinessTimeZone
{
    WIB,
    WITA,
    WIT
}

public class Business
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public bool IsDemo { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }

    /// <summary>Wajib untuk usaha nyata, kosong untuk demo.</summary>
    public BusinessTimeZone? TimeZone { get; set; }

    /// <summary>SHA-256 dari kode akses. Kodenya sendiri tidak disimpan.</summary>
    [MaxLength(64)]
    public string? AccessCodeHash { get; set; }

    /// <summary>Terakhir kali pemilik membuka halaman usahanya. Kosong untuk demo.</summary>
    public DateTimeOffset? LastOpenedAt { get; set; }

    /// <summary>Hari terakhir yang pemeriksaan paginya sudah selesai, menurut zona usaha.</summary>
    public DateOnly? LastMorningCheckOn { get; set; }
}
